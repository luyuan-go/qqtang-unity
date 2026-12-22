package probe

import (
	"bytes"
	"compress/gzip"
	"crypto/rand"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"slices"
	"sort"
	"sync"
	"time"

	"qqtang/internal/game/match"
	"qqtang/internal/protocol/game"
)

// JudgedRoundsConfig switches on rounds in which every client is its own referee.
// The server gives each battle message one number and one time stamp, sends it to
// every player, its author included, and stores it. It decides nothing. All
// clients run the same rules over the same messages and report what came out;
// what most of them report is booked exactly as if the arbitrator had said it.
//
// The other end, with the layout of the datagrams, is JudgedRound.cs in the Unity
// client. Off, or with one player in the room whose client cannot judge, a round
// runs the way it always did.
type JudgedRoundsConfig struct {
	Enabled bool `json:"enabled"`
	// RecordPath is the folder for the stored rounds, relative to the config file.
	RecordPath string `json:"record_path,omitempty"`
}

const (
	judgedAnnounceSchema uint16 = 0x7A00 // client to server, once after login: its rules version (u16)
	judgedStartSchema    uint16 = 0x7A01 // server to client, before GAME_BEGIN: game ID (u32), this player's key
	judgedDatagramSchema uint16 = 0x7A02 // both ways: one datagram over TCP, where no UDP gets through
	judgedReportSchema   uint16 = 0x7A03 // client to server: game ID (u32), whom to look at (u16), round time (u32)

	judgedReferee uint16 = 0xFFF0 // the arbitrator of a judged round: nobody in the room
	judgedServer  uint16 = 0xFFFF // the author of what the server itself puts into the stream

	judgedHeaderSize    = 20
	judgedMaxDatagram   = 1100
	judgedRepeatMS      = 60 // a message goes out again with every datagram until it is this old
	judgedSendGap       = 10 * time.Millisecond
	judgedSendIdle      = 25 * time.Millisecond
	judgedSendWithin    = time.Second     // send only to who was heard this recently
	judgedPresentWithin = 3 * time.Second // whose word counts, and who is waited for
	judgedAbandonedFor  = 90 * time.Second
)

type judgedRounds struct {
	mu     sync.RWMutex
	byRoom map[uint16]*judgedRound
	byKey  map[[8]byte]*judgedSeat
}

// judgedRoundCard is what remains of a round for its players' reports.
type judgedRoundCard struct {
	gameID   uint32
	record   string            // its file, under RecordPath
	uins     map[uint16]uint32 // by player ID
	mu       sync.Mutex
	reported map[[2]uint32]bool // reporter and suspect
}

type judgedRound struct {
	card         *judgedRoundCard
	roomID       uint16
	gameID       uint32
	rulesVersion uint16
	freeRule     bool
	gameBegin    []byte
	battle       *match.CompetitiveBattle
	began        time.Time
	wake         chan struct{} // something to send
	voted        chan struct{} // something to book
	over         chan struct{}
	settling     bool // booker only: the result is booked

	// mu is a leaf: nothing else is locked or called while it is held.
	mu      sync.Mutex
	seats   []*judgedSeat
	entries []judgedEntry
	facts   map[string]*judgedFact
	open    []*judgedFact // not booked yet, in the order they were first reported
}

type judgedEntry struct {
	stamp        uint32
	from, schema uint16
	body         []byte
}

type judgedSeat struct {
	round    *judgedRound
	playerID uint16
	uin      uint32
	key      [8]byte

	session *connectionSession
	gone    bool
	heardAt time.Time
	udp     *net.UDPConn // nil: this player's datagrams come and go over TCP
	address *net.UDPAddr
	overTCP chan []byte
	taken   uint32 // the last of its own messages that is in the stream
	acked   int    // it has the stream up to here without a gap
	repeat  bool   // it asked for what comes after that
	stored  int
}

type judgedFact struct {
	schema uint16
	body   []byte
	votes  []judgedVote
}

type judgedVote struct {
	seat    *judgedSeat
	session *connectionSession
	config  ListenerConfig
	schema  uint16
	packet  []byte
}

func signal(channel chan struct{}) {
	select {
	case channel <- struct{}{}:
	default:
	}
}

// startJudgedRound returns nil when this room plays the old way.
func (server *Server) startJudgedRound(session *connectionSession, gameBegin []byte) *judgedRound {
	if !server.config.JudgedRounds.Enabled {
		return nil
	}
	battle, err := server.competitiveBattle(session.CurrentGameID)
	if err != nil {
		return nil // adventure
	}
	room, err := server.sessionRoom(session)
	if err != nil {
		return nil
	}
	begin, err := game.InspectLocalPacket(gameBegin)
	if err != nil {
		return nil
	}
	round := &judgedRound{
		roomID: session.RoomID, gameID: session.CurrentGameID, freeRule: room.Snapshot().Properties.UsesFreeRule(),
		gameBegin: begin.Payload, battle: battle, began: time.Now(),
		wake: make(chan struct{}, 1), voted: make(chan struct{}, 1), over: make(chan struct{}),
		facts: make(map[string]*judgedFact),
	}
	round.card = &judgedRoundCard{
		gameID: round.gameID, uins: make(map[uint16]uint32), reported: make(map[[2]uint32]bool),
		record: fmt.Sprintf("%s-room%d-game%d.qrr", round.began.Format("2006-01-02/150405"), round.roomID, round.gameID),
	}
	members := make(map[uint16]*connectionSession)
	for _, member := range server.liveRoomRoutingSessions(session.RoomID) {
		members[uint16(member.livePlayerID.Load())] = member
	}
	participants := battle.Participants()
	for _, participant := range participants {
		member := members[participant.PlayerID]
		version := uint32(0)
		if member != nil && participant.Source == match.CompetitiveParticipantHuman {
			version = member.judgedVersion.Load()
		}
		if version == 0 || len(round.seats) != 0 && uint16(version) != round.rulesVersion || len(participants) < 2 {
			server.log(logEvent{
				Level: "info", Event: "judged_round_not_possible", RoomID: fmt.Sprint(round.roomID),
				Result: fmt.Sprintf("game_%d_player_%d_rules_%d", round.gameID, participant.PlayerID, version),
			})
			return nil
		}
		round.rulesVersion = uint16(version)
		seat := &judgedSeat{
			round: round, playerID: participant.PlayerID, uin: member.liveUIN.Load(), session: member,
			overTCP: make(chan []byte, 4),
		}
		_, _ = rand.Read(seat.key[:]) // crypto/rand never fails
		round.seats = append(round.seats, seat)
		round.card.uins[seat.playerID] = seat.uin
	}
	for _, seat := range round.seats {
		seat.session.lastJudged.Store(round.card)
	}
	battle.SetArbitrator(judgedReferee)

	server.judged.mu.Lock()
	if server.judged.byRoom == nil {
		server.judged.byRoom = make(map[uint16]*judgedRound)
		server.judged.byKey = make(map[[8]byte]*judgedSeat)
	}
	server.judged.byRoom[round.roomID] = round
	for _, seat := range round.seats {
		server.judged.byKey[seat.key] = seat
	}
	server.judged.mu.Unlock()
	server.runBackground(func() { server.sendJudgedRound(round) })
	server.runBackground(func() { server.bookJudgedRound(round) })
	server.log(logEvent{
		Level: "info", Event: "judged_round_started", RoomID: fmt.Sprint(round.roomID),
		Result: fmt.Sprintf("game_%d_players_%d_rules_%d", round.gameID, len(round.seats), round.rulesVersion),
	})
	return round
}

// announceJudgedRound tells every player its key. It has to go out before GAME_BEGIN.
func (server *Server) announceJudgedRound(round *judgedRound) {
	for _, seat := range round.seats {
		body := append(binary.BigEndian.AppendUint32(nil, round.gameID), seat.key[:]...)
		packet, err := game.BuildLocalGameEventPushForRecipient(seat.session.packetTemplate(), round.roomID, server.nextGameDataSequence(), judgedStartSchema, body)
		if err != nil {
			server.log(logEvent{Level: "error", Event: "judged_round_announce_failed", ConnectionID: seat.session.connectionID, RoomID: fmt.Sprint(round.roomID), ErrorContext: err.Error()})
			continue
		}
		server.writeTCP(seat.session.connection, seat.session.connectionID, seat.session.localAddress, seat.session.remoteAddress, packet, "qqt_judged_round_start")
	}
}

// endJudgedRound is safe to call for any game, more than once, and from anywhere.
func (server *Server) endJudgedRound(gameID uint32) {
	if !server.config.JudgedRounds.Enabled {
		return
	}
	var round *judgedRound
	server.judged.mu.Lock()
	for roomID, candidate := range server.judged.byRoom {
		if candidate.gameID == gameID {
			round = candidate
			delete(server.judged.byRoom, roomID)
			for _, seat := range round.seats {
				delete(server.judged.byKey, seat.key)
			}
		}
	}
	server.judged.mu.Unlock()
	if round == nil {
		return
	}
	close(round.over)
	save := func() {
		path, err := round.save(server.config.JudgedRounds.RecordPath)
		if err != nil {
			server.log(logEvent{Level: "error", Event: "judged_round_record_failed", RoomID: fmt.Sprint(round.roomID), Result: fmt.Sprintf("game_%d", gameID), ErrorContext: err.Error()})
			return
		}
		server.log(logEvent{Level: "info", Event: "judged_round_recorded", RoomID: fmt.Sprint(round.roomID), Result: path})
	}
	if !server.runBackground(save) {
		save() // the server is shutting down
	}
}

func (server *Server) judgedRoundIn(roomID uint16) *judgedRound {
	server.judged.mu.RLock()
	defer server.judged.mu.RUnlock()
	return server.judged.byRoom[roomID]
}

// handleJudgedDatagram takes one datagram off the UDP socket. False: it is somebody else's.
// A packet of the original client starts with its own length, so none starts with "QR".
func (server *Server) handleJudgedDatagram(connection *net.UDPConn, remote *net.UDPAddr, data []byte) bool {
	if !server.config.JudgedRounds.Enabled || len(data) < judgedHeaderSize || data[0] != 'Q' || data[1] != 'R' {
		return false
	}
	server.takeJudgedDatagram(data, connection, remote)
	return true
}

func (server *Server) takeJudgedDatagram(data []byte, connection *net.UDPConn, remote *net.UDPAddr) {
	if len(data) < judgedHeaderSize || data[2] != 1 && data[2] != 3 {
		return
	}
	server.judged.mu.RLock()
	seat := server.judged.byKey[[8]byte(data[3:11])]
	server.judged.mu.RUnlock()
	if seat == nil {
		return // the round is over
	}
	round := seat.round
	round.mu.Lock()
	news := round.take(seat, data)
	firstOverTCP := connection == nil && (seat.udp != nil || seat.heardAt.IsZero())
	seat.udp, seat.address, seat.heardAt = connection, remote, time.Now()
	round.mu.Unlock()
	if firstOverTCP {
		server.runBackground(func() { server.sendJudgedOverTCP(seat) })
	}
	if news {
		signal(round.wake)
	}
}

// take appends what is new in one datagram. The caller holds round.mu.
func (round *judgedRound) take(seat *judgedSeat, data []byte) (news bool) {
	if seat.gone {
		return false
	}
	seat.repeat = data[2] == 3
	if acked := int(binary.BigEndian.Uint32(data[11:])); acked > seat.acked && acked <= len(round.entries) {
		seat.acked = acked
	}
	number, at := binary.BigEndian.Uint32(data[15:]), judgedHeaderSize
	for count := data[19]; count > 0 && at+4 <= len(data); count-- {
		end := at + 4 + int(binary.BigEndian.Uint16(data[at+2:]))
		if end > len(data) {
			break
		}
		if number == seat.taken+1 {
			if !round.mayStore(seat, end-at) {
				break
			}
			seat.taken = number
			round.add(seat.playerID, binary.BigEndian.Uint16(data[at:]), data[at+4:end])
			news = true
		}
		number, at = number+1, end
	}
	return news || seat.repeat
}

func (round *judgedRound) now() uint32 { return uint32(time.Since(round.began) / time.Millisecond) }

func (round *judgedRound) add(from, schema uint16, body []byte) {
	round.entries = append(round.entries, judgedEntry{stamp: round.now(), from: from, schema: schema, body: bytes.Clone(body)})
}

// mayStore bounds what one player can make the server keep and pass on: 16 KB at
// once and 4 KB per second, several times what the busiest player says. What is
// over it is not lost, the client repeats it.
func (round *judgedRound) mayStore(seat *judgedSeat, size int) bool {
	if size += 10; seat.stored+size > 16<<10+4*int(round.now()) {
		return false
	}
	seat.stored += size
	return true
}

// sayInJudgedRoom puts a message of the server's own into the stream of the round
// this room plays, if it plays a judged one.
func (server *Server) sayInJudgedRoom(roomID, schema uint16, body []byte) {
	round := server.judgedRoundIn(roomID)
	if round == nil {
		return
	}
	round.mu.Lock()
	round.add(judgedServer, schema, body)
	round.mu.Unlock()
	signal(round.wake)
}

// relayIntoJudgedRoom does the same for a finished notification packet.
func (server *Server) relayIntoJudgedRoom(roomID uint16, notification []byte) {
	if server.judgedRoundIn(roomID) == nil {
		return
	}
	inspection, err := game.InspectLocalPacket(notification)
	if err != nil || inspection.Command != game.GameEventNotifyCommand {
		return
	}
	// The result reaches the clients over TCP, with the points the server added.
	if event, parseErr := game.ParseNotifyGameEventPayload(inspection.Payload); parseErr == nil && event.Schema != game.NotifyGameOverEvent {
		server.sayInJudgedRoom(roomID, event.Schema, event.Body)
	}
}

func (server *Server) leaveJudgedRound(session *connectionSession) {
	round := server.judgedRoundIn(session.RoomID)
	if round == nil {
		return
	}
	round.mu.Lock()
	for _, seat := range round.seats {
		if seat.playerID == session.Profile.PlayerID {
			seat.gone = true
		}
	}
	round.mu.Unlock()
	server.sayInJudgedRoom(session.RoomID, game.NotifyPlayerLeave, binary.BigEndian.AppendUint16(nil, session.Profile.PlayerID))
	signal(round.voted) // one less to wait for
}

// datagramsFor continues the stream for one player: with everything younger than
// judgedRepeatMS, or from the last message it has when it asked for that. The
// caller holds round.mu.
func (round *judgedRound) datagramsFor(seat *judgedSeat) (datagrams [][]byte) {
	now, next, limit := round.now(), seat.acked, 1
	if seat.repeat {
		limit, seat.repeat = 4, false
	} else {
		next = max(next, sort.Search(len(round.entries), func(i int) bool { return round.entries[i].stamp+judgedRepeatMS >= now }))
	}
	for len(datagrams) < limit {
		first, until := next, now
		datagram := append(make([]byte, 0, judgedMaxDatagram), 'Q', 'R', 2)
		datagram = append(datagram, seat.key[:]...)
		datagram = append(datagram, make([]byte, judgedHeaderSize-len(datagram))...)
		for ; next < len(round.entries); next++ {
			entry := &round.entries[next]
			if next-first == 255 || next > first && len(datagram)+10+len(entry.body) > judgedMaxDatagram {
				until = round.entries[next-1].stamp
				break
			}
			datagram = binary.BigEndian.AppendUint32(datagram, entry.stamp)
			datagram = binary.BigEndian.AppendUint16(datagram, entry.from)
			datagram = binary.BigEndian.AppendUint16(datagram, entry.schema)
			datagram = binary.BigEndian.AppendUint16(datagram, uint16(len(entry.body)))
			datagram = append(datagram, entry.body...)
		}
		binary.BigEndian.PutUint32(datagram[11:], until)
		binary.BigEndian.PutUint32(datagram[15:], uint32(first)+1)
		datagram[19] = byte(next - first)
		datagrams = append(datagrams, datagram)
		if next == len(round.entries) {
			break
		}
	}
	return datagrams
}

func (server *Server) sendJudgedRound(round *judgedRound) {
	type outgoing struct {
		udp      *net.UDPConn
		address  *net.UDPAddr
		datagram []byte
	}
	timer := time.NewTimer(judgedSendIdle)
	defer timer.Stop()
	var sent time.Time
	for {
		select {
		case <-server.done:
			return
		case <-round.over:
			return
		case <-round.wake:
			time.Sleep(judgedSendGap - time.Since(sent))
		case <-timer.C:
		}
		sent = time.Now()
		timer.Reset(judgedSendIdle)

		var out []outgoing
		abandoned := sent.Sub(round.began) > judgedAbandonedFor
		round.mu.Lock()
		for _, seat := range round.seats {
			silence := sent.Sub(seat.heardAt)
			abandoned = abandoned && silence > judgedAbandonedFor
			if seat.gone || silence > judgedSendWithin {
				continue
			}
			for _, datagram := range round.datagramsFor(seat) {
				if seat.udp != nil {
					out = append(out, outgoing{seat.udp, seat.address, datagram})
					continue
				}
				select {
				case seat.overTCP <- datagram:
				default: // still busy with the last ones; the next datagram repeats it
				}
			}
		}
		round.mu.Unlock()
		for _, o := range out {
			_, _ = o.udp.WriteToUDP(o.datagram, o.address) // lost or refused is the same: the next one repeats it
		}
		if abandoned {
			server.endJudgedRound(round.gameID)
			return
		}
	}
}

// sendJudgedOverTCP has its own goroutine: a player whose connection is stuck must not hold up the others.
func (server *Server) sendJudgedOverTCP(seat *judgedSeat) {
	for {
		select {
		case <-server.done:
			return
		case <-seat.round.over:
			return
		case datagram := <-seat.overTCP:
			seat.round.mu.Lock()
			session, back := seat.session, seat.udp != nil
			seat.round.mu.Unlock()
			if back {
				return
			}
			packet, err := game.BuildLocalGameEventPushForRecipient(session.packetTemplate(), seat.round.roomID, server.nextGameDataSequence(), judgedDatagramSchema, datagram)
			if err != nil {
				continue
			}
			// Not writeTCP: forty of these per second do not belong in the capture and the log.
			session.sendMu.Lock()
			_ = session.connection.SetWriteDeadline(time.Now().Add(10 * time.Second))
			_, _ = session.connection.Write(packet) // a broken connection shows in its read loop
			session.sendMu.Unlock()
		}
	}
}

// handleJudgedMessage takes the TCP messages that belong to a judged round. False: it goes the ordinary way.
func (server *Server) handleJudgedMessage(config ListenerConfig, session *connectionSession, packet []byte) bool {
	if !server.config.JudgedRounds.Enabled {
		return false
	}
	inspection, err := game.InspectLocalPacket(packet)
	uin := session.liveUIN.Load()
	if err != nil || inspection.Command != game.GameEventRequestCommand || len(inspection.Payload) < 14 || uin == 0 || inspection.EnvelopeUIN != uin {
		return false
	}
	// REQUEST_PLAY: UIN (u32), client tag (u32), length (u16), schema (little-endian u32), body.
	fact, body := inspection.Payload[10:], inspection.Payload[14:]
	schema := uint16(binary.LittleEndian.Uint32(fact))
	switch schema {
	case judgedAnnounceSchema:
		if len(body) == 2 {
			session.judgedVersion.Store(uint32(binary.BigEndian.Uint16(body)))
		}
		return true
	case judgedDatagramSchema:
		server.takeJudgedDatagram(body, nil, nil)
		return true
	case judgedReportSchema:
		server.reportJudgedPlayer(session, uin, body)
		return true
	}
	round := server.judgedRoundIn(uint16(session.liveRoomID.Load()))
	if round == nil {
		return isJudgedFact(schema) && comesAfterJudgedRound(session)
	}
	if isJudgedFact(schema) {
		round.vote(uin, string(fact), judgedVote{session: session, config: config, schema: schema, packet: packet})
		return true
	}
	switch schema {
	case game.RequestUseItem, game.RequestPreparedUseProp, game.RequestCancelUseProp, game.RequestWrestle:
		return false // the server's to answer; relayIntoJudgedRoom passes the answer on
	case game.NotifyUseEmotion:
		if len(body) == game.UseEmotionBodySize && binary.BigEndian.Uint32(body) == uin {
			server.sayInJudgedRoom(round.roomID, schema, body)
		}
	}
	return true // anything else would let one player decide alone
}

func isJudgedFact(schema uint16) bool {
	switch schema {
	case game.PlayerBeExploded, game.PlayerBeHarmed, game.NotifyPlayerDieEvent, game.NotifyPlayerKilled, game.NotifyPlayerSaved,
		game.NotifyPlayerGetItem, game.NotifyPlayerRelive, game.NotifyPlayerGetBun, game.NotifyPlayerPutBun,
		game.NotifyNPCDropItem, game.NotifyBombExplode, game.NotifyGameOverEvent:
		return true
	}
	return false
}

// comesAfterJudgedRound is true for what was on its way when the round ended.
func comesAfterJudgedRound(session *connectionSession) bool {
	last := session.lastJudged.Load()
	session.mu.Lock()
	defer session.mu.Unlock()
	return last != nil && (session.CurrentGameID == 0 || session.CurrentGameID == last.gameID)
}

// reportJudgedPlayer notes which stored round somebody should look at, and from
// where. It works until the reporter plays the next judged round.
func (server *Server) reportJudgedPlayer(session *connectionSession, uin uint32, body []byte) {
	card := session.lastJudged.Load()
	if card == nil || len(body) != 10 || binary.BigEndian.Uint32(body) != card.gameID {
		return
	}
	playerID := binary.BigEndian.Uint16(body[4:])
	suspect := card.uins[playerID]
	if suspect == 0 || suspect == uin {
		return
	}
	card.mu.Lock()
	again := card.reported[[2]uint32{uin, suspect}]
	card.reported[[2]uint32{uin, suspect}] = true
	card.mu.Unlock()
	if again {
		return
	}
	line, err := json.Marshal(struct {
		Time     time.Time `json:"time"`
		Record   string    `json:"record"`
		Reporter uint32    `json:"reporter"`
		Suspect  uint32    `json:"suspect"`
		PlayerID uint16    `json:"player_id"`
		AtMS     uint32    `json:"at_ms"`
	}{time.Now(), card.record, uin, suspect, playerID, binary.BigEndian.Uint32(body[6:])})
	if err == nil {
		err = appendLine(filepath.Join(server.config.JudgedRounds.RecordPath, "reports.jsonl"), line)
	}
	entry := logEvent{Level: "info", Event: "judged_player_reported", ConnectionID: session.connectionID, Result: string(line)}
	if err != nil {
		entry.Level, entry.ErrorContext = "error", err.Error()
	}
	server.log(entry)
}

func appendLine(path string, line []byte) error {
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return err
	}
	file, err := os.OpenFile(path, os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
	if err != nil {
		return err
	}
	_, err = file.Write(append(line, '\n'))
	if closeErr := file.Close(); err == nil {
		err = closeErr
	}
	return err
}

func (round *judgedRound) vote(uin uint32, fact string, vote judgedVote) {
	round.mu.Lock()
	defer round.mu.Unlock()
	at := slices.IndexFunc(round.seats, func(seat *judgedSeat) bool { return seat.uin == uin && !seat.gone })
	if at < 0 || !round.mayStore(round.seats[at], len(vote.packet)) {
		return
	}
	vote.seat = round.seats[at]
	vote.seat.session = vote.session
	known := round.facts[fact]
	if known == nil {
		known = &judgedFact{schema: vote.schema, body: []byte(fact[4:])}
		round.facts[fact] = known
		round.open = append(round.open, known)
	}
	if !slices.ContainsFunc(known.votes, func(other judgedVote) bool { return other.seat == vote.seat }) {
		known.votes = append(known.votes, vote)
		signal(round.voted)
	}
}

// nextFact returns the oldest open fact that more than half of the players who are
// there agree on. Who has not been heard for a while is not waited for.
func (round *judgedRound) nextFact() (vote judgedVote, ok bool) {
	round.mu.Lock()
	defer round.mu.Unlock()
	there := func(seat *judgedSeat) bool { return !seat.gone && time.Since(seat.heardAt) < judgedPresentWithin }
	present := 0
	for _, seat := range round.seats {
		if there(seat) {
			present++
		}
	}
	for i, fact := range round.open {
		votes := 0
		for _, candidate := range fact.votes {
			if there(candidate.seat) {
				vote = candidate
				votes++
			}
		}
		if votes*2 > present {
			round.open = slices.Delete(round.open, i, i+1)
			fact.votes = nil
			return vote, true
		}
	}
	return judgedVote{}, false
}

func (server *Server) bookJudgedRound(round *judgedRound) {
	ticker := time.NewTicker(500 * time.Millisecond) // somebody may have fallen silent
	defer ticker.Stop()
	for {
		select {
		case <-server.done:
			return
		case <-round.over:
			return
		case <-round.voted:
		case <-ticker.C:
		}
		for vote, ok := round.nextFact(); ok; vote, ok = round.nextFact() {
			server.bookJudgedFact(round, vote)
		}
	}
}

// bookJudgedFact runs the message of one of its reporters through the ordinary
// dispatcher, with that player as the arbitrator for just this one command.
func (server *Server) bookJudgedFact(round *judgedRound, vote judgedVote) {
	if round.settling && vote.schema == game.NotifyGameOverEvent {
		return // the last kill has already closed the match
	}
	session := vote.session
	id, local, remote := session.connectionID, session.localAddress, session.remoteAddress
	outcome := newTCPDispatchOutcome(vote.config, vote.packet)
	err := runRoomActor(server, round.roomID, "judged-fact", func() error {
		session.mu.Lock()
		defer session.mu.Unlock()
		session.applyPendingProfile()
		session.applyPendingProjections()
		if session.CurrentGameID != round.gameID {
			return fmt.Errorf("player %d is not in game %d any more", vote.seat.playerID, round.gameID)
		}
		round.battle.SetArbitrator(vote.seat.playerID)
		defer round.battle.SetArbitrator(judgedReferee)
		server.dispatchGameEventStage(vote.config, session, id, local, remote, vote.packet, &outcome)
		return nil
	})
	if err != nil {
		server.log(logEvent{Level: "warn", Event: "judged_fact_not_booked", ConnectionID: id, RoomID: fmt.Sprint(round.roomID), Result: fmt.Sprintf("game_%d_0x%04X", round.gameID, vote.schema), ErrorContext: err.Error()})
		return
	}
	if !outcome.requiresOrderedDelivery() {
		if outcome.postResponse != nil {
			outcome.postResponse()
		}
		return
	}
	round.settling = round.settling || outcome.completeCompetitiveAfterSend
	// In the background, because the sequence contains the pause before the
	// result, up to ten seconds in which players still pick up a Boss's treasure.
	server.runBackground(func() {
		server.deliverTCPSequence(tcpSequenceDelivery{
			connection: session.connection, config: vote.config, session: session, connectionID: id,
			local: local, remote: remote, request: vote.packet,
			response: outcome.response, result: outcome.result, followUp: outcome.followUp, followUpResult: outcome.followUpResult,
			startFollowUp: outcome.startFollowUp, startFollowUpResult: outcome.startFollowUpResult, startFollowUpDelay: outcome.startFollowUpDelay,
			postResponse: outcome.postResponse, afterFollowUp: outcome.afterFollowUp, afterStartFollowUp: outcome.afterStartFollowUp,
			competitiveRoomSettlement: outcome.competitiveRoomSettlement,
		})
		if outcome.completeCompetitiveAfterSend {
			server.settleJudgedRound(round, id, *outcome.competitiveRoomSettlement)
		}
	})
}

// settleJudgedRound closes the match through whoever is still there: the player
// whose report ended it may have left during the pause.
func (server *Server) settleJudgedRound(round *judgedRound, connectionID string, settlement competitiveRoomSettlementCommit) {
	err := runRoomActor(server, round.roomID, "judged-result", func() error {
		members := server.liveRoomMatchSessions(round.roomID, round.gameID)
		if len(members) == 0 {
			server.removeCompetitiveBattle(round.gameID)
			return nil
		}
		return server.completeCompetitiveRoomMatchOnRoomActor(members[0], connectionID, settlement)
	})
	if err != nil {
		server.log(logEvent{Level: "error", Event: "competitive_match_completion_failed", ConnectionID: connectionID, RoomID: fmt.Sprint(round.roomID), Result: fmt.Sprintf("game_%d", round.gameID), ErrorContext: err.Error()})
	}
}

// save writes the round so that it can be played again, by RoundRecord.cs in the
// Unity client. gzip, big-endian: "QRR1", rules version (u16), flags (u8, 1 = free
// rule), room ID (u16), start (Unix ms, u64), length (ms, u32), GAME_BEGIN (u16
// length, payload), players (u8 count; ID u16, UIN u32 each), messages (u32 count;
// stamp u32, from u16, schema u16, u16 length, body each), and last what was
// reported but not by enough players (u16 count; u8 voters, their IDs, schema u16,
// u16 length, body each).
//
// shortcut: nothing deletes old records (about 20 KB per round); delete old day folders by hand until there is a review
// service that knows which ones it still needs.
func (round *judgedRound) save(directory string) (string, error) {
	round.mu.Lock()
	record := append([]byte("QRR1"), byte(round.rulesVersion>>8), byte(round.rulesVersion), 0)
	if round.freeRule {
		record[6] = 1
	}
	record = binary.BigEndian.AppendUint16(record, round.roomID)
	record = binary.BigEndian.AppendUint64(record, uint64(round.began.UnixMilli()))
	record = binary.BigEndian.AppendUint32(record, round.now())
	record = binary.BigEndian.AppendUint16(record, uint16(len(round.gameBegin)))
	record = append(record, round.gameBegin...)
	record = append(record, byte(len(round.seats)))
	for _, seat := range round.seats {
		record = binary.BigEndian.AppendUint16(record, seat.playerID)
		record = binary.BigEndian.AppendUint32(record, seat.uin)
	}
	record = binary.BigEndian.AppendUint32(record, uint32(len(round.entries)))
	for _, entry := range round.entries {
		record = binary.BigEndian.AppendUint32(record, entry.stamp)
		record = binary.BigEndian.AppendUint16(record, entry.from)
		record = binary.BigEndian.AppendUint16(record, entry.schema)
		record = binary.BigEndian.AppendUint16(record, uint16(len(entry.body)))
		record = append(record, entry.body...)
	}
	disputed := round.open[:min(len(round.open), 0xFFFF)]
	record = binary.BigEndian.AppendUint16(record, uint16(len(disputed)))
	for _, fact := range disputed {
		record = append(record, byte(len(fact.votes)))
		for _, vote := range fact.votes {
			record = binary.BigEndian.AppendUint16(record, vote.seat.playerID)
		}
		record = binary.BigEndian.AppendUint16(record, fact.schema)
		record = binary.BigEndian.AppendUint16(record, uint16(len(fact.body)))
		record = append(record, fact.body...)
	}
	round.mu.Unlock()

	path := filepath.Join(directory, filepath.FromSlash(round.card.record))
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return "", err
	}
	var packed bytes.Buffer
	writer := gzip.NewWriter(&packed)
	_, _ = writer.Write(record) // into memory
	_ = writer.Close()
	return path, os.WriteFile(path, packed.Bytes(), 0o644)
}
