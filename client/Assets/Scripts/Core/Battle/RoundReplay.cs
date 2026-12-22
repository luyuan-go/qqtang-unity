using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    /// <summary>
    /// Plays a stored round: what somebody who only watched would have seen. The screen can be shown like any round's, and
    /// the judge beside it reaches the very verdicts the players' clients reached, as long as the rules are the same version.
    /// </summary>
    public sealed class RoundReplay
    {
        private const uint StepMs = Rule1BattleSimulation.MovementProjectionStepMs;

        public Rule1BattleSimulation Screen { get; } = new Rule1BattleSimulation();
        public JudgedRound Round { get; }

        public RoundReplay(RoundRecord record, LoadedMapData map)
        {
            Screen.Initialize(record.Begin, map, 0, record.UsesFreeRule, judged: true);
            Round = new JudgedRound(record.Begin, map, record.UsesFreeRule, Screen, new byte[JudgedRound.KeyLength]);
            Round.Load(record);
        }

        /// <summary>Goes on to this time of the round. To go back, start a new replay: four minutes take about 0.1 s.</summary>
        public void AdvanceTo(uint ms)
        {
            while (true)
            {
                Round.Pump(0); // everything is there already, so it takes what is due by the screen's time
                if (Screen.IsFinished || Screen.ElapsedMs + StepMs > ms) return;
                Screen.Step(StepMs, BattleDirection.None, false);
            }
        }
    }
}
