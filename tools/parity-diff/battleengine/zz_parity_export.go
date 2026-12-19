package battleengine

// ParityExpirePassStates runs on its own the pass-expiry phase that Step runs first (step.go, expireNativePassState).
// This file exists only in the temp copy made by tools/run-parity-diff.ps1, never in the repository's server/.
// The movement-packet dump (tools/parity-diff/probe) needs it: the server's publisher projects the path from the
// snapshot taken before Step, so in the frame where a bubble pass runs out it still sees the pass as active and
// publishes the new path one frame late. The native frame expires the pass (FUN_005d3422) before movement and
// packet production (FUN_005f3810), which is the order the client follows. It reports whether anything expired.
func (engine *Engine) ParityExpirePassStates() bool {
	expired := false
	for index := range engine.actors {
		actor := &engine.actors[index]
		wasActive := actor.NativePassActive
		engine.expireNativePassState(actor)
		expired = expired || wasActive != actor.NativePassActive
	}
	return expired
}
