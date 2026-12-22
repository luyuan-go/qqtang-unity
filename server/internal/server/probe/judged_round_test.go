package probe

import (
	"bytes"
	"compress/gzip"
	"encoding/binary"
	"io"
	"net"
	"os"
	"path/filepath"
	"testing"
	"time"

	"qqtang/internal/game/match"
	roomstate "qqtang/internal/game/room"
	"qqtang/internal/protocol/capture"
	"qqtang/internal/protocol/game"
)

type judgedTestPlayer struct {
	session *connectionSession
	events  chan game.NotifyGameEvent // what the server sends this player over TCP
}

// newJudgedTest starts a match of three players, each against the others, whose
// clients announced these rules versions (0 = said nothing, like the original client).
func newJudgedTest(t *testing.T, enabled bool, versions ...uint32) (*Server, []judgedTestPlayer) {
	t.Helper()
	captureWriter, err := capture.Open(t.TempDir() + "/capture.jsonl")
	if err != nil {
		t.Fatal(err)
	}
	server := &Server{
		liveSessions: make(map[net.Conn]*connectionSession), logWriter: io.Discard, capture: captureWriter,
		config:          Config{JudgedRounds: JudgedRoundsConfig{Enabled: enabled, RecordPath: t.TempDir()}},
		serverLifecycle: newServerLifecycle(),
	}
	var players []judgedTestPlayer
	var participants []match.CompetitiveParticipant
	for index, version := range versions {
		id := uint16(index + 1)
		serverEnd, clientEnd := net.Pipe()
		profile := game.DefaultPlayerProfile()
		profile.PlayerID, profile.GameInfo.RoleID = id, byte(id)
		player := judgedTestPlayer{
			session: &connectionSession{UIN: 1_000_000 + uint32(id), Profile: profile, CurrentGameID: 5, CurrentMapID: 905},
			events:  make(chan game.NotifyGameEvent, 1000),
		}
		if index == 0 {
			if err = server.createSessionRoom(player.session, 7, byte(roomstate.GameTypeCompetitiveNoItem)); err != nil {
				t.Fatal(err)
			}
		} else {
			if err = server.worldState().EnterLobby(player.session.UIN, profile); err != nil {
				t.Fatal(err)
			}
			if _, err = server.worldState().JoinRoom(player.session.UIN, profile, 7, byte(id), byte(id)); err != nil {
				t.Fatal(err)
			}
			state, _ := server.sessionRoom(players[0].session)
			if _, err = state.SetReady(id, true); err != nil {
				t.Fatal(err)
			}
			player.session.setRoomID(7)
			player.session.worldUIN = player.session.UIN
		}
		player.session.setUIN(player.session.UIN)
		player.session.judgedVersion.Store(version)
		player.session.notePacket(testLocalRoutedPacket(t, game.ReadyCommand, 3, 0xffff, 1, player.session.UIN))
		server.registerLiveSession(player.session, serverEnd, "test", "local", "remote")
		go func() {
			for {
				header := make([]byte, 4)
				if _, readErr := io.ReadFull(clientEnd, header); readErr != nil {
					return
				}
				packet := append(header, make([]byte, binary.BigEndian.Uint32(header)-4)...)
				if _, readErr := io.ReadFull(clientEnd, packet[4:]); readErr != nil {
					return
				}
				inspection, inspectErr := game.InspectLocalPacket(packet)
				if inspectErr != nil || inspection.Command != game.GameEventNotifyCommand || len(inspection.Payload) < 14 {
					continue
				}
				// NOTIFY_PLAY: room (u16), sequence (u32), length (u32), schema (little-endian u32), body.
				payload := inspection.Payload
				player.events <- game.NotifyGameEvent{Schema: uint16(binary.LittleEndian.Uint32(payload[10:])), Body: payload[14:]}
			}
		}()
		t.Cleanup(func() { serverEnd.Close(); clientEnd.Close() })
		players = append(players, player)
		participants = append(participants, match.CompetitiveParticipant{PlayerID: id, RoleID: byte(id), TeamID: byte(id)})
	}
	if _, err = server.worldState().StartMatchWithID(players[0].session.UIN, 5); err != nil {
		t.Fatal(err)
	}
	battle, err := match.NewCompetitiveBattle(5, 905, 1, participants)
	if err != nil {
		t.Fatal(err)
	}
	server.competitiveBattles = map[uint32]*match.CompetitiveBattle{5: battle}
	t.Cleanup(func() {
		server.endJudgedRound(5)
		close(server.done)
		server.wg.Wait()
		captureWriter.Close()
	})
	return server, players
}

func startJudgedTest(t *testing.T) (*Server, []judgedTestPlayer, *judgedRound) {
	t.Helper()
	server, players := newJudgedTest(t, true, 1, 1, 1)
	round := server.startJudgedRound(players[0].session, testLocalRoutedPacketWithPayload(t, game.GameBeginNotifyCommand, 3, 0xffff, 1, 1_000_001, []byte("begin")))
	if round == nil {
		t.Fatal("no judged round although every client can judge")
	}
	return server, players, round
}

type judgedTestEntry struct {
	number, stamp uint32
	from, schema  uint16
	body          string
}

func judgedClientDatagram(kind byte, seat *judgedSeat, acked, first uint32, bodies ...string) []byte {
	datagram := append([]byte{'Q', 'R', kind}, seat.key[:]...)
	datagram = binary.BigEndian.AppendUint32(datagram, acked)
	datagram = binary.BigEndian.AppendUint32(datagram, first)
	datagram = append(datagram, byte(len(bodies)))
	for _, body := range bodies {
		datagram = binary.BigEndian.AppendUint16(datagram, game.PlayerMoveSchema)
		datagram = binary.BigEndian.AppendUint16(datagram, uint16(len(body)))
		datagram = append(datagram, body...)
	}
	return datagram
}

func parseJudgedServerDatagram(t *testing.T, seat *judgedSeat, datagram []byte) (until uint32, entries []judgedTestEntry) {
	t.Helper()
	if !bytes.HasPrefix(datagram, append([]byte{'Q', 'R', 2}, seat.key[:]...)) {
		t.Fatalf("server datagram header % x", datagram[:min(len(datagram), 11)])
	}
	number, at := binary.BigEndian.Uint32(datagram[15:]), 20
	for range datagram[19] {
		end := at + 10 + int(binary.BigEndian.Uint16(datagram[at+8:]))
		entries = append(entries, judgedTestEntry{
			number: number, stamp: binary.BigEndian.Uint32(datagram[at:]), from: binary.BigEndian.Uint16(datagram[at+4:]),
			schema: binary.BigEndian.Uint16(datagram[at+6:]), body: string(datagram[at+10 : end]),
		})
		number, at = number+1, end
	}
	if at != len(datagram) {
		t.Fatalf("%d bytes after the last message", len(datagram)-at)
	}
	return binary.BigEndian.Uint32(datagram[11:]), entries
}

func judgedTestPacket(t *testing.T, player judgedTestPlayer, schema uint16, body []byte) []byte {
	t.Helper()
	payload, err := game.MarshalGameEventPayload(player.session.UIN, 1, schema, body)
	if err != nil {
		t.Fatal(err)
	}
	return testLocalRoutedPacketWithPayload(t, game.GameEventRequestCommand, 3, 0xffff, 7, player.session.UIN, payload)
}

var judgedTestListener = ListenerConfig{Name: "test", Response: ResponseConfig{QQTGameEventRelay: true}}

func waitFor(t *testing.T, what string, done func() bool) {
	t.Helper()
	for deadline := time.Now().Add(5 * time.Second); !done(); time.Sleep(5 * time.Millisecond) {
		if time.Now().After(deadline) {
			t.Fatal("waited in vain for " + what)
		}
	}
}

func TestJudgedRoundNeedsTheSwitchAndEveryClient(t *testing.T) {
	for _, test := range []struct {
		name     string
		enabled  bool
		versions []uint32
	}{
		{"switched off", false, []uint32{1, 1, 1}},
		{"one original client", true, []uint32{1, 0, 1}},
		{"different rules", true, []uint32{1, 1, 2}},
		{"nobody to agree with", true, []uint32{1}},
	} {
		t.Run(test.name, func(t *testing.T) {
			if len(test.versions) == 1 {
				server := &Server{config: Config{JudgedRounds: JudgedRoundsConfig{Enabled: true}}, logWriter: io.Discard}
				battle, err := match.NewCompetitiveBattle(5, 905, 1, []match.CompetitiveParticipant{{PlayerID: 1, RoleID: 1, TeamID: 1}, {PlayerID: 20_001, RoleID: 1, TeamID: 2, Source: match.CompetitiveParticipantVirtualAI}})
				if err != nil {
					t.Fatal(err)
				}
				server.competitiveBattles = map[uint32]*match.CompetitiveBattle{5: battle}
				owner := &connectionSession{UIN: 1_000_001, Profile: game.DefaultPlayerProfile(), CurrentGameID: 5}
				if err = server.createSessionRoom(owner, 7, byte(roomstate.GameTypeCompetitiveNoItem)); err != nil {
					t.Fatal(err)
				}
				if server.startJudgedRound(owner, testLocalRoutedPacket(t, game.GameBeginNotifyCommand, 3, 0xffff, 1, 1_000_001)) != nil {
					t.Fatal("a round against bots became a judged one")
				}
				return
			}
			server, players := newJudgedTest(t, test.enabled, test.versions...)
			if server.startJudgedRound(players[0].session, testLocalRoutedPacket(t, game.GameBeginNotifyCommand, 3, 0xffff, 1, 1_000_001)) != nil {
				t.Fatal("judged round started")
			}
			battle, _ := server.competitiveBattle(5)
			if battle.ArbitratorPlayerID() != 1 {
				t.Fatalf("arbitrator is %d, want the elected player", battle.ArbitratorPlayerID())
			}
			death, _ := (game.PlayerDeathEvent{PlayerID: 2, ClientTime: 1}).MarshalNetworkBinary()
			if server.handleJudgedMessage(judgedTestListener, players[1].session, judgedTestPacket(t, players[1], game.NotifyPlayerDieEvent, death)) {
				t.Fatal("a message of an ordinary round did not go the ordinary way")
			}
			if !test.enabled {
				if server.handleJudgedMessage(judgedTestListener, players[1].session, judgedTestPacket(t, players[1], judgedAnnounceSchema, []byte{0, 1})) ||
					server.handleJudgedDatagram(nil, nil, append([]byte("QR\x01"), make([]byte, 17)...)) {
					t.Fatal("switched off, the server still takes messages of judged rounds")
				}
			}
		})
	}
}

func TestJudgedRoundOrdersAndRepeats(t *testing.T) {
	round := &judgedRound{began: time.Now()}
	one, two := &judgedSeat{round: round, playerID: 1, key: [8]byte{1}}, &judgedSeat{round: round, playerID: 2, key: [8]byte{2}}
	taken := func() (all string) {
		for _, entry := range round.entries {
			all += string(rune('0'+entry.from)) + string(entry.body) + " "
		}
		return all
	}
	round.take(one, judgedClientDatagram(1, one, 0, 1, "a", "b"))
	round.take(two, judgedClientDatagram(1, two, 0, 1, "a"))
	round.take(one, judgedClientDatagram(1, one, 0, 1, "a", "b", "c")) // repeats
	round.take(one, judgedClientDatagram(1, one, 0, 5, "e"))           // the fourth got lost
	round.take(two, judgedClientDatagram(1, two, 0, 2, "b")[:22])      // cut off
	round.take(one, judgedClientDatagram(1, one, 0, 3, "c", "d", "e"))
	if want := "1a 1b 2a 1c 1d 1e "; taken() != want {
		t.Fatalf("stream %q, want %q", taken(), want)
	}

	until, entries := parseJudgedServerDatagram(t, two, round.datagramsFor(two)[0])
	if len(entries) != 6 || entries[0].number != 1 || entries[5].number != 6 || entries[2].from != 2 || entries[2].schema != game.PlayerMoveSchema || until < entries[5].stamp {
		t.Fatalf("datagram until %d: %+v", until, entries)
	}
	round.began = round.began.Add(-100 * time.Millisecond) // 100 ms later
	until, entries = parseJudgedServerDatagram(t, two, round.datagramsFor(two)[0])
	if len(entries) != 0 || until < 100 || binary.BigEndian.Uint32(round.datagramsFor(two)[0][15:]) != 7 {
		t.Fatalf("datagram until %d repeats old messages: %+v", until, entries)
	}
	round.take(two, judgedClientDatagram(3, two, 2, 2)) // has 1 and 2, misses the third
	if _, entries = parseJudgedServerDatagram(t, two, round.datagramsFor(two)[0]); len(entries) != 4 || entries[0].number != 3 {
		t.Fatalf("after asking from the third on: %+v", entries)
	}
	round.take(two, judgedClientDatagram(1, two, 99, 2)) // cannot have more than there is
	if two.acked != 2 {
		t.Fatalf("confirmed up to %d", two.acked)
	}

	// Far behind: at most four datagrams at once, each says up to where it is complete.
	for range 300 {
		round.add(1, game.PlayerMoveSchema, make([]byte, 29))
	}
	round.entries[len(round.entries)-1].stamp += 5
	round.take(two, judgedClientDatagram(3, two, 6, 2))
	datagrams, next := round.datagramsFor(two), uint32(7)
	if len(datagrams) != 4 {
		t.Fatalf("%d datagrams, want 4", len(datagrams))
	}
	for _, datagram := range datagrams {
		until, entries = parseJudgedServerDatagram(t, two, datagram)
		if len(datagram) > judgedMaxDatagram || len(entries) < 20 || entries[0].number != next || until != entries[len(entries)-1].stamp {
			t.Fatalf("%d bytes from %d, complete until %d: %d messages", len(datagram), next, until, len(entries))
		}
		next += uint32(len(entries))
	}
	big := &judgedRound{began: time.Now()}
	big.add(judgedServer, game.CreateNPCBossEvent, make([]byte, 1500))
	big.add(1, game.PlayerMoveSchema, nil)
	if _, entries = parseJudgedServerDatagram(t, two, big.datagramsFor(&judgedSeat{key: two.key})[0]); len(entries) != 1 {
		t.Fatalf("a message larger than a datagram must travel alone, got %d", len(entries))
	}

	// Nobody can fill the server's memory. What is refused now is taken when the client repeats it later.
	flood := make([]string, 60)
	for i := range flood {
		flood[i] = string(make([]byte, 1000))
	}
	before := len(round.entries)
	round.take(two, judgedClientDatagram(1, two, 0, 2, flood...))
	if stored := len(round.entries) - before; stored < 10 || stored > 20 {
		t.Fatalf("%d of 60 large messages stored", stored)
	}
	round.began = round.began.Add(-time.Minute)
	round.take(two, judgedClientDatagram(1, two, 0, 2, flood...))
	if stored := len(round.entries) - before; stored != 60 {
		t.Fatalf("%d of 60 large messages stored a minute later", stored)
	}
}

func TestJudgedRoundTravelsOverUDPAndTCP(t *testing.T) {
	server, players, round := startJudgedTest(t)
	server.announceJudgedRound(round)
	for index, player := range players {
		start := <-player.events
		if start.Schema != judgedStartSchema || binary.BigEndian.Uint32(start.Body) != 5 || !bytes.Equal(start.Body[4:], round.seats[index].key[:]) {
			t.Fatalf("player %d got 0x%04X % x", index+1, start.Schema, start.Body)
		}
	}
	serverUDP, clientUDP := listenRoomPeerUDPTest(t), listenRoomPeerUDPTest(t)
	server.handleJudgedDatagram(serverUDP, clientUDP.LocalAddr().(*net.UDPAddr), judgedClientDatagram(1, round.seats[0], 0, 1, "by udp"))
	if !server.handleJudgedMessage(judgedTestListener, players[1].session, judgedTestPacket(t, players[1], judgedDatagramSchema, judgedClientDatagram(1, round.seats[1], 0, 1, "by tcp"))) {
		t.Fatal("a datagram that came over TCP was not taken")
	}
	stranger := *round.seats[0]
	stranger.key[7]++
	if !server.handleJudgedDatagram(serverUDP, clientUDP.LocalAddr().(*net.UDPAddr), judgedClientDatagram(1, &stranger, 0, 2, "forged")) {
		t.Fatal("a datagram with a wrong key must be dropped, not passed on")
	}

	both := func(entries []judgedTestEntry) bool {
		return len(entries) == 2 && entries[0].from == 1 && entries[0].body == "by udp" && entries[1].from == 2 && entries[1].body == "by tcp"
	}
	buffer := make([]byte, 2000)
	waitFor(t, "both messages by UDP", func() bool {
		_ = clientUDP.SetReadDeadline(time.Now().Add(time.Second))
		n, err := clientUDP.Read(buffer)
		if err != nil {
			t.Fatal(err)
		}
		_, entries := parseJudgedServerDatagram(t, round.seats[0], buffer[:n])
		return both(entries)
	})
	waitFor(t, "both messages by TCP", func() bool {
		event := <-players[1].events
		_, entries := parseJudgedServerDatagram(t, round.seats[1], event.Body)
		return event.Schema == judgedDatagramSchema && both(entries)
	})
	if len(players[2].events) != 0 {
		t.Fatal("something was sent to a player who has not been heard yet")
	}
}

func TestJudgedRoundBooksWhatMostReport(t *testing.T) {
	server, players, round := startJudgedTest(t)
	battle, _ := server.competitiveBattle(5)
	hear := func(indexes ...int) {
		for _, index := range indexes {
			server.handleJudgedDatagram(nil, nil, judgedClientDatagram(1, round.seats[index], 0, 1))
		}
	}
	report := func(schema uint16, body []byte, indexes ...int) {
		t.Helper()
		hear(0, 1, 2)
		for _, index := range indexes {
			if !server.handleJudgedMessage(judgedTestListener, players[index].session, judgedTestPacket(t, players[index], schema, body)) {
				t.Fatalf("0x%04X of player %d went the ordinary way", schema, index+1)
			}
		}
	}
	death := func(playerID uint16) []byte {
		body, err := (game.PlayerDeathEvent{PlayerID: playerID, ClientTime: 4000, PosX: 100, PosY: 100}).MarshalNetworkBinary()
		if err != nil {
			t.Fatal(err)
		}
		return body
	}
	kill, err := (game.PlayerKilledEvent{PlayerInteractionEvent: game.PlayerInteractionEvent{PlayerID: 1, DestinationPlayerID: 2, ClientTime: 5000}}).MarshalNetworkBinary()
	if err != nil {
		t.Fatal(err)
	}
	kills := func(playerID uint16) uint32 {
		statistics, statisticsErr := battle.PlayerStatistics(playerID)
		if statisticsErr != nil {
			t.Fatal(statisticsErr)
		}
		return statistics.KillCount
	}

	// One player alone cannot make anybody lose, not even by repeating it, nor ask for it the old way.
	report(game.NotifyPlayerDieEvent, death(1), 2, 2, 2)
	report(game.NotifyPlayerKilled, kill, 0)
	report(game.RequestKillPlayer, kill[:12], 0)
	time.Sleep(50 * time.Millisecond)
	if kills(1) != 0 || len(round.open) != 2 || battle.IsConcluded() {
		t.Fatalf("booked on one player's word: %d kills, %d open", kills(1), len(round.open))
	}
	if battle.ArbitratorPlayerID() != judgedReferee {
		t.Fatalf("arbitrator of a judged round is %d", battle.ArbitratorPlayerID())
	}

	report(game.NotifyPlayerKilled, kill, 1)
	waitFor(t, "the kill two of three report", func() bool { return kills(1) == 1 })
	report(game.NotifyPlayerKilled, kill, 2)

	// The last death ends the round; everybody gets the result and the round is stored.
	report(game.NotifyPlayerDieEvent, death(3), 1, 2)
	for index, player := range players {
		waitFor(t, "the result", func() bool {
			hear(0, 1, 2)
			select {
			case event := <-player.events:
				if event.Schema != game.NotifyGameOverEvent {
					return false
				}
				over, parseErr := game.ParseGameOverData(event.Body)
				if parseErr != nil {
					t.Fatal(parseErr)
				}
				for _, result := range over.Results {
					if (result.Result == game.GameResultWin) != (result.PlayerID == 1) {
						t.Fatalf("player %d is told %+v", index+1, over.Results)
					}
				}
				return true
			default:
				return false
			}
		})
	}
	waitFor(t, "the end of the round", func() bool { return server.judgedRoundIn(7) == nil })
	server.wg.Wait()
	files, _ := filepath.Glob(filepath.Join(server.config.JudgedRounds.RecordPath, "*", "*.qrr"))
	if len(files) != 1 {
		t.Fatalf("stored rounds: %v", files)
	}
	packed, err := os.ReadFile(files[0])
	if err != nil {
		t.Fatal(err)
	}
	reader, err := gzip.NewReader(bytes.NewReader(packed))
	if err != nil {
		t.Fatal(err)
	}
	record, err := io.ReadAll(reader)
	if err != nil {
		t.Fatal(err)
	}
	disputed := append([]byte{0, 1, 1, 0, 3, 0x0F, 0xA7, 0, 11}, death(1)...) // one: by one voter, player 3, a death
	if !bytes.HasPrefix(record, []byte("QRR1\x00\x01\x00\x00\x07")) || !bytes.HasSuffix(record, disputed) {
		t.Fatalf("record % x", record)
	}

	// What was still on its way is not refused, the next ordinary round goes the ordinary way.
	session := players[1].session
	if late := judgedTestPacket(t, players[1], game.NotifyPlayerDieEvent, death(3)); !server.handleJudgedMessage(judgedTestListener, session, late) {
		t.Fatal("the last facts of a round that has just ended went the ordinary way")
	} else if session.CurrentGameID = 6; server.handleJudgedMessage(judgedTestListener, session, late) {
		t.Fatal("a fact of the next, ordinary round was swallowed")
	}

	// Players may report each other until the next judged round, once.
	accuse := func(gameID uint32, playerID uint16) {
		body := binary.BigEndian.AppendUint16(binary.BigEndian.AppendUint32(nil, gameID), playerID)
		if !server.handleJudgedMessage(judgedTestListener, session, judgedTestPacket(t, players[1], judgedReportSchema, binary.BigEndian.AppendUint32(body, 1234))) {
			t.Fatal("a player's report went the ordinary way")
		}
	}
	accuse(5, 3)
	accuse(5, 3) // again
	accuse(5, 2) // himself
	accuse(5, 9) // nobody
	accuse(4, 1) // another round
	accuse(5, 1)
	lines, err := os.ReadFile(filepath.Join(server.config.JudgedRounds.RecordPath, "reports.jsonl"))
	name, _ := filepath.Rel(server.config.JudgedRounds.RecordPath, files[0])
	if err != nil || bytes.Count(lines, []byte("\n")) != 2 || !bytes.Contains(lines, []byte(`"record":"`+filepath.ToSlash(name)+`","reporter":1000002,"suspect":1000003,"player_id":3,"at_ms":1234}`)) {
		t.Fatalf("reports of players %s %v", lines, err)
	}
}

func TestJudgedResultDoesNotDependOnWhoReportedIt(t *testing.T) {
	server, players, round := startJudgedTest(t)
	for _, seat := range round.seats {
		server.handleJudgedDatagram(nil, nil, judgedClientDatagram(1, seat, 0, 1))
	}
	for _, loser := range players[1:] {
		death, _ := (game.PlayerDeathEvent{PlayerID: loser.session.Profile.PlayerID, ClientTime: 9}).MarshalNetworkBinary()
		for _, reporter := range players[1:] {
			server.handleJudgedMessage(judgedTestListener, reporter.session, judgedTestPacket(t, reporter, game.NotifyPlayerDieEvent, death))
		}
	}
	battle, _ := server.competitiveBattle(5)
	waitFor(t, "the last death", battle.IsConcluded)
	for _, loser := range players[1:] { // both go before the result is out
		loser.session.mu.Lock()
		err := server.handleActiveAdventureExitToLobby(loser.session, "test")
		loser.session.mu.Unlock()
		if err != nil {
			t.Fatal(err)
		}
	}
	waitFor(t, "the end of the round", func() bool { return server.judgedRoundIn(7) == nil })
	server.wg.Wait()
	if winner := players[0].session; winner.CurrentGameID != 0 || winner.Profile.GameInfo.WinNum != 1 {
		t.Fatalf("the winner is left behind in game %d with %d wins", winner.CurrentGameID, winner.Profile.GameInfo.WinNum)
	}
}

func TestJudgedSculptureExplosionComesFromTheReferee(t *testing.T) {
	battle, err := match.NewCompetitiveBattleWithRuleConfig(1, 1218, 1, []match.CompetitiveParticipant{{PlayerID: 1, RoleID: 1, TeamID: 1}, {PlayerID: 2, RoleID: 1, TeamID: 2}},
		match.CompetitiveRuleConfig{ConclusionPolicy: match.CompetitiveConclusionClientRule, PlayerLifecycle: match.CompetitivePlayerTimedRespawn, Objective: match.CompetitiveObjectiveSculpture})
	if err != nil {
		t.Fatal(err)
	}
	for reporter, counts := range map[uint16]bool{1: true, 2: false, judgedReferee: true} {
		event := game.GameEvent{Schema: game.NotifyBombExplode, Body: sculptureDamageExplosionBody(t, reporter, 1, false)}
		if err = recordCompetitiveSculptureExplosion(battle, 1, event); (err == nil) != counts {
			t.Fatalf("explosion reported under ID %d: %v", reporter, err)
		}
	}
}

func TestJudgedRoundGoesOnWithoutWhoLeft(t *testing.T) {
	server, players, round := startJudgedTest(t)
	for index, seat := range round.seats {
		server.handleJudgedDatagram(nil, nil, judgedClientDatagram(1, seat, 0, 1))
		if index == 1 {
			continue
		}
		death, _ := (game.PlayerDeathEvent{PlayerID: 2, ClientTime: 9}).MarshalNetworkBinary()
		if index == 0 { // one of three is not enough, one of two neither
			server.handleJudgedMessage(judgedTestListener, players[0].session, judgedTestPacket(t, players[0], game.NotifyPlayerDieEvent, death))
		}
	}
	players[2].session.mu.Lock()
	err := server.handleActiveAdventureExitToLobby(players[2].session, "test")
	players[2].session.mu.Unlock()
	if err != nil {
		t.Fatal(err)
	}
	round.mu.Lock()
	last := round.entries[len(round.entries)-1]
	gone := round.seats[2].gone
	round.mu.Unlock()
	if !gone || last.from != judgedServer || last.schema != game.NotifyPlayerLeave || !bytes.Equal(last.body, []byte{0, 3}) {
		t.Fatalf("after player 3 left: gone %t, last message %+v", gone, last)
	}
	battle, _ := server.competitiveBattle(5)
	if battle.IsConcluded() || battle.ArbitratorPlayerID() != judgedReferee {
		t.Fatalf("concluded %t, arbitrator %d", battle.IsConcluded(), battle.ArbitratorPlayerID())
	}
	// Player 2 falls silent; then player 1 is the only one there and its word is enough.
	round.mu.Lock()
	round.seats[1].heardAt = time.Now().Add(-time.Minute)
	round.mu.Unlock()
	waitFor(t, "what the only player left reports", battle.IsConcluded)
}
