using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>One actor the target choice may pick, as the host measured it now.</summary>
    internal struct AnklagerWatcherCandidate
    {
        internal AnklagerActor Actor;
        /// <summary>Guilt in this Anklager's own ledger.</summary>
        internal float Score;
        internal AnklagerStage Stage;
        /// <summary>Present and judged with the current settings: a living player, or a living enemy while monsters are judged.</summary>
        internal bool Judged;
    }

    /// <summary>
    /// Whom one Anklager accuses: the judged actor with the highest score that is at least suspicious and whose
    /// respite has passed. It keeps its target for <see cref="AnklagerWatcherTuning.TargetHoldSeconds"/>, and after
    /// that until a challenger scores more than the target's score times
    /// <see cref="AnklagerWatcherTuning.ChallengerFactor"/> plus <see cref="AnklagerWatcherTuning.ChallengerMargin"/>.
    /// </summary>
    internal sealed class AnklagerWatcherTargetChoice
    {
        private readonly Dictionary<AnklagerActor, float> _respite = new Dictionary<AnklagerActor, float>();

        /// <summary>None for nobody.</summary>
        internal AnklagerActor Target { get; private set; }

        /// <summary>When the current target was picked.</summary>
        internal float FocusSince { get; private set; }

        /// <summary>
        /// Chooses again. <paramref name="candidates"/> lists the actors that are present now; one missing from
        /// it, the current target included, is gone.
        /// </summary>
        internal void Update(float now, AnklagerWatcherCandidate[] candidates, int count)
        {
            AnklagerActor best = AnklagerActor.None;
            float bestScore = 0f;
            bool currentValid = false;
            float currentScore = 0f;
            for (int i = 0; i < count; i++)
            {
                AnklagerWatcherCandidate candidate = candidates[i];
                if (!Eligible(candidate, now))
                    continue;

                if (best.IsNone || candidate.Score > bestScore)
                {
                    best = candidate.Actor;
                    bestScore = candidate.Score;
                }

                if (candidate.Actor == Target)
                {
                    currentValid = true;
                    currentScore = candidate.Score;
                }
            }

            if (currentValid && best != Target
                && (now - FocusSince < AnklagerWatcherTuning.TargetHoldSeconds
                    || bestScore < currentScore * AnklagerWatcherTuning.ChallengerFactor + AnklagerWatcherTuning.ChallengerMargin))
            {
                best = Target;
            }

            if (best != Target)
            {
                Target = best;
                FocusSince = now;
            }
        }

        /// <summary>
        /// The actor was forgiven. <paramref name="keptGuilt"/> is true when some of its guilt survived: it then
        /// leaves the actor alone for <see cref="AnklagerWatcherTuning.RespiteSeconds"/>. Either way it stops
        /// accusing it now.
        /// </summary>
        internal void Forgive(AnklagerActor actor, float now, bool keptGuilt)
        {
            if (keptGuilt)
                _respite[actor] = now + AnklagerWatcherTuning.RespiteSeconds;
            else
                _respite.Remove(actor);

            if (Target == actor)
            {
                Target = AnklagerActor.None;
                FocusSince = now;
            }
        }

        /// <summary>The actor left for good (a disconnect or a despawn): its respite goes, and a later actor with its id starts clean.</summary>
        internal void Forget(AnklagerActor actor)
        {
            _respite.Remove(actor);
            if (Target == actor)
                Target = AnklagerActor.None;
        }

        internal bool InRespite(AnklagerActor actor, float now) => _respite.TryGetValue(actor, out float until) && now < until;

        private bool Eligible(in AnklagerWatcherCandidate candidate, float now)
        {
            return candidate.Judged && !candidate.Actor.IsNone && candidate.Stage >= AnklagerStage.Suspicious && !InRespite(candidate.Actor, now);
        }
    }
}
