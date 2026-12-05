namespace Y4NGZAnklager
{
    /// <summary>One actor near the Anklager, as the host measured it for the calm look.</summary>
    internal struct AnklagerWatcherNearby
    {
        internal AnklagerActor Actor;
        /// <summary>From the Anklager, in metres.</summary>
        internal float Distance;
        /// <summary>It has attacked someone this round.</summary>
        internal bool Fighting;
        /// <summary>Inside the glance's wide cone with nothing in between.</summary>
        internal bool InGlanceView;
    }

    /// <summary>
    /// Whom the calm Anklager watches and where its eye rests. It watches the nearest player for 40 to 90 s, or,
    /// while it observes creatures and no player is near, the nearest creature for 15 to 35 s, a fighting one
    /// counting at half its distance. While it observes creatures its eye also glances at the others: every
    /// 0.9 s for 0.8 s during the first 6 s, later with a chance of 0.45 every 3 to 6 s, for 1.2 to 2.5 s.
    /// </summary>
    internal sealed class AnklagerWatcherLook
    {
        private float _observeUntil;
        private float _glanceUntil;
        private float _nextGlance;
        private float _surveyUntil;

        internal AnklagerActor Observed { get; private set; }

        internal AnklagerActor GlanceAt { get; private set; }

        /// <summary>The spawn survey starts now.</summary>
        internal void BeginSurvey(float now) => _surveyUntil = now + AnklagerWatcherTuning.SurveySeconds;

        internal bool Surveying(float now) => now < _surveyUntil;

        /// <summary>
        /// The actor to observe. The current one stays while its time lasts and it is in
        /// <paramref name="range"/>; <paramref name="nearby"/> lists the present actors within that range.
        /// </summary>
        internal AnklagerActor PickObserved(float now, AnklagerWatcherNearby[] nearby, int count, float range, bool observeCreatures, IAnklagerWatcherDice dice)
        {
            if (!Observed.IsNone && now < _observeUntil && Contains(nearby, count, Observed, range))
                return Observed;

            AnklagerActor best = AnklagerActor.None;
            float bestDistance = 0f;
            for (int i = 0; i < count; i++)
            {
                if (nearby[i].Actor.IsPlayer && nearby[i].Distance <= range && (best.IsNone || nearby[i].Distance < bestDistance))
                {
                    best = nearby[i].Actor;
                    bestDistance = nearby[i].Distance;
                }
            }

            if (best.IsNone && observeCreatures)
            {
                for (int i = 0; i < count; i++)
                {
                    if (nearby[i].Actor.IsPlayer || nearby[i].Distance > range)
                        continue;

                    float distance = nearby[i].Fighting ? nearby[i].Distance * AnklagerWatcherTuning.FightingDistanceShare : nearby[i].Distance;
                    if (best.IsNone || distance < bestDistance)
                    {
                        best = nearby[i].Actor;
                        bestDistance = distance;
                    }
                }
            }

            Observed = best;
            _observeUntil = now + (best.IsPlayer
                ? dice.Range(AnklagerWatcherTuning.ObservePlayerMin, AnklagerWatcherTuning.ObservePlayerMax)
                : dice.Range(AnklagerWatcherTuning.ObserveCreatureMin, AnklagerWatcherTuning.ObserveCreatureMax));
            return best;
        }

        /// <summary>A glance check is due now; the host then lists the actors within <see cref="GlanceRange"/> for <see cref="Glance"/>.</summary>
        internal bool GlanceDue(float now, bool observeCreatures) => observeCreatures && now >= _nextGlance;

        /// <summary>How far a glance reaches: the detection range during the survey, else 34.3 m.</summary>
        internal float GlanceRange(float now, float detectionRange) => Surveying(now) ? detectionRange : AnklagerWatcherTuning.GlanceRange;

        /// <summary>The due glance check: perhaps a glance at one of the others in view.</summary>
        internal void Glance(float now, AnklagerWatcherNearby[] nearby, int count, IAnklagerWatcherDice dice)
        {
            bool survey = Surveying(now);
            _nextGlance = now + (survey
                ? AnklagerWatcherTuning.SurveyGlanceInterval
                : dice.Range(AnklagerWatcherTuning.GlanceIntervalMin, AnklagerWatcherTuning.GlanceIntervalMax));
            if (!survey && dice.Next() >= AnklagerWatcherTuning.GlanceChance)
                return;

            int others = 0;
            for (int i = 0; i < count; i++)
            {
                if (nearby[i].InGlanceView && nearby[i].Actor != Observed)
                    others++;
            }

            if (others == 0)
                return;

            int pick = (int)(dice.Next() * others);
            for (int i = 0; i < count; i++)
            {
                if (!nearby[i].InGlanceView || nearby[i].Actor == Observed)
                    continue;

                if (pick-- == 0)
                {
                    GlanceAt = nearby[i].Actor;
                    _glanceUntil = now + (survey
                        ? AnklagerWatcherTuning.SurveyGlanceSeconds
                        : dice.Range(AnklagerWatcherTuning.GlanceMin, AnklagerWatcherTuning.GlanceMax));
                    return;
                }
            }
        }

        /// <summary>Where the eye rests now: the glance while it lasts, else the observed actor.</summary>
        internal AnklagerActor LookAt(float now) => !GlanceAt.IsNone && now < _glanceUntil ? GlanceAt : Observed;

        /// <summary>The actor is gone: it is no longer watched or glanced at.</summary>
        internal void Forget(AnklagerActor actor)
        {
            if (Observed == actor)
                Observed = AnklagerActor.None;
            if (GlanceAt == actor)
                GlanceAt = AnklagerActor.None;
        }

        private static bool Contains(AnklagerWatcherNearby[] nearby, int count, AnklagerActor actor, float range)
        {
            for (int i = 0; i < count; i++)
            {
                if (nearby[i].Actor == actor)
                    return nearby[i].Distance <= range;
            }

            return false;
        }
    }
}
