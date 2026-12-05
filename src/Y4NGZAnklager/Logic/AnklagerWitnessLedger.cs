using System;
using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>One actor hurt or killed another, as the pure ledger raises it.</summary>
    internal readonly struct AnklagerWitnessHarm
    {
        internal readonly AnklagerActor Attacker;
        internal readonly AnklagerActor Victim;
        internal readonly int Damage;
        internal readonly bool Killed;
        internal readonly AnklagerWitnessPoint Scene;
        internal readonly double Time;
        /// <summary>The victim was innocent against the attacker, as the rules judged it for this harm.</summary>
        internal readonly bool Innocent;

        internal AnklagerWitnessHarm(AnklagerActor attacker, AnklagerActor victim, int damage, bool killed, AnklagerWitnessPoint scene, double time, bool innocent)
        {
            Attacker = attacker;
            Victim = victim;
            Damage = damage;
            Killed = killed;
            Scene = scene;
            Time = time;
            Innocent = innocent;
        }
    }

    /// <summary>A harm the rules count as a crime, as the pure ledger raises it.</summary>
    internal readonly struct AnklagerWitnessCrime
    {
        internal readonly AnklagerActor Offender;
        internal readonly AnklagerActor Victim;
        internal readonly AnklagerCrimeKind Kind;
        /// <summary>Guilt added to the ledger of everything that happened, every multiplier included.</summary>
        internal readonly float Points;
        internal readonly bool Repeat;
        internal readonly bool VictimFavored;
        internal readonly AnklagerWitnessPoint Scene;
        internal readonly double Time;
        /// <summary>Names the crime: unique on the host, never 0, the same wherever the crime is raised.</summary>
        internal readonly int Id;

        internal AnklagerWitnessCrime(AnklagerActor offender, AnklagerActor victim, AnklagerCrimeKind kind, float points, bool repeat, bool victimFavored, AnklagerWitnessPoint scene, double time, int id)
        {
            Offender = offender;
            Victim = victim;
            Kind = kind;
            Points = points;
            Repeat = repeat;
            VictimFavored = victimFavored;
            Scene = scene;
            Time = time;
            Id = id;
        }
    }

    /// <summary>What the ledger asks of the world. The plugin answers from the game; the tests answer as they like.</summary>
    internal interface IAnklagerWitnessWorld<TWatcher>
    {
        AnklagerWitnessSettings Settings { get; }

        /// <summary>A living player in the round or a spawned enemy that is not dead.</summary>
        bool IsPresent(AnklagerActor actor);

        /// <summary>A player that left the round or an enemy that despawned: its records are forgotten.</summary>
        bool IsGone(AnklagerActor actor);

        /// <summary>What a crime against <paramref name="victim"/> is multiplied by: 1 for a victim the Anklager does not favor.</summary>
        float ProtectMultiplier(AnklagerActor victim);

        /// <summary>The watcher sees the offender, or sees the victim or the scene with the offender close by in plain view.</summary>
        bool Sees(TWatcher watcher, AnklagerActor offender, AnklagerActor victim, AnklagerWitnessPoint scene);

        /// <summary>Metres from the watcher to the scene.</summary>
        float DistanceTo(TWatcher watcher, AnklagerWitnessPoint scene);

        /// <summary>The watcher sees the offender standing within <paramref name="radius"/> metres of the scene.</summary>
        bool SeesNear(TWatcher watcher, AnklagerActor offender, AnklagerWitnessPoint scene, float radius);

        /// <summary>An Anklager's blast struck the actor a moment ago: a death now is the Anklager's, and no one else's.</summary>
        bool StruckRecently(AnklagerActor actor);

        /// <summary>
        /// The actor can be judged (the judgement seam's <c>CanBeJudged</c>): an enemy the blast cannot remove is
        /// never recorded as an offender.
        /// </summary>
        bool CanBeJudged(AnklagerActor actor);
    }

    /// <summary>
    /// The host's ledger: the record of everything that happened per actor, and per Anklager (the watcher) the
    /// record of what it perceived. It turns harm into crimes against innocents, scores them, lets them fade and
    /// forgives. It keeps nothing while no watcher is registered.
    /// </summary>
    internal sealed class AnklagerWitnessLedger<TWatcher> where TWatcher : class
    {
        private readonly IAnklagerWitnessWorld<TWatcher> _world;
        private readonly List<Watcher> _watchers = new List<Watcher>();
        private readonly Dictionary<AnklagerActor, AnklagerWitnessRecord> _records = new Dictionary<AnklagerActor, AnklagerWitnessRecord>();
        /// <summary>(attacker, victim): when the attacker last started a fight with the victim.</summary>
        private readonly Dictionary<(AnklagerActor, AnklagerActor), double> _aggression = new Dictionary<(AnklagerActor, AnklagerActor), double>();
        /// <summary>(victim, offender): the offender committed a crime against the victim.</summary>
        private readonly HashSet<(AnklagerActor, AnklagerActor)> _wronged = new HashSet<(AnklagerActor, AnklagerActor)>();
        /// <summary>(victim, offender): whether the victim was innocent at the offender's first hit, and since when.</summary>
        private readonly Dictionary<(AnklagerActor, AnklagerActor), Innocence> _innocence = new Dictionary<(AnklagerActor, AnklagerActor), Innocence>();
        /// <summary>Victim: who hurt it last, and when.</summary>
        private readonly Dictionary<AnklagerActor, LastHit> _lastHit = new Dictionary<AnklagerActor, LastHit>();
        private readonly Dictionary<AnklagerActor, double> _nextWrath = new Dictionary<AnklagerActor, double>();
        private readonly List<Pending> _pending = new List<Pending>();
        /// <summary>Enemy: the player its owner saw land the killing hit, and when.</summary>
        private readonly Dictionary<AnklagerActor, LastHit> _killers = new Dictionary<AnklagerActor, LastHit>();
        private readonly List<AnklagerActor> _actorScratch = new List<AnklagerActor>();
        private readonly List<AnklagerActor> _gone = new List<AnklagerActor>();
        private readonly HashSet<AnklagerActor> _checked = new HashSet<AnklagerActor>();
        private readonly List<(AnklagerActor, AnklagerActor)> _pairScratch = new List<(AnklagerActor, AnklagerActor)>();
        private readonly List<AnklagerWitnessCrime> _confirmed = new List<AnklagerWitnessCrime>();
        private double _lastTick = double.NaN;
        private int _lastCrimeId;

        internal AnklagerWitnessLedger(IAnklagerWitnessWorld<TWatcher> world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        /// <summary>
        /// Every harm with a known attacker, crime or not. A kill raises it before the kill touches any ledger: before
        /// its murder is committed and before the death forgives the victim.
        /// </summary>
        internal event Action<AnklagerWitnessHarm> Harmed;

        /// <summary>A harm became a crime, perceived or not.</summary>
        internal event Action<AnklagerWitnessCrime> CrimeCommitted;

        /// <summary>A watcher took the crime into its own ledger with this weight: 1 seen, 0.6 sensed, 0.75 heard and confirmed later.</summary>
        internal event Action<TWatcher, AnklagerWitnessCrime, float, AnklagerPerception> CrimePerceived;

        /// <summary>An actor's guilt was cleared in every ledger: forgiven at death, or forgotten when it left.</summary>
        internal event Action<AnklagerActor> Forgiven;

        /// <summary>An actor's perceived stage reached Furious, at most once per <see cref="AnklagerChatLines.WrathCooldownSeconds"/> per actor.</summary>
        internal event Action<AnklagerActor> Wrath;

        internal int WatcherCount => _watchers.Count;

        internal void AddWatcher(TWatcher owner)
        {
            if (owner != null && Find(owner) == null)
                _watchers.Add(new Watcher(owner));
        }

        /// <summary>Removes one Anklager's ledger. With the last one gone, everything is forgotten.</summary>
        internal void RemoveWatcher(TWatcher owner)
        {
            for (int i = 0; i < _watchers.Count; i++)
            {
                if (ReferenceEquals(_watchers[i].Owner, owner))
                {
                    _watchers.RemoveAt(i);
                    break;
                }
            }

            if (_watchers.Count == 0)
                Clear();
        }

        /// <summary>Forgets every record; the watchers stay registered with empty ledgers.</summary>
        internal void Clear()
        {
            _records.Clear();
            _aggression.Clear();
            _wronged.Clear();
            _innocence.Clear();
            _lastHit.Clear();
            _nextWrath.Clear();
            _pending.Clear();
            _killers.Clear();
            for (int i = 0; i < _watchers.Count; i++)
                _watchers[i].Clear();
            _confirmed.Clear();
            _actorScratch.Clear();
            _gone.Clear();
            _checked.Clear();
            _pairScratch.Clear();
            _lastTick = double.NaN;
        }

        /// <summary>
        /// One harm. <paramref name="harmless"/> is true for an enemy victim whose type is on the harmless list, decided
        /// by the caller while it can still see the enemy. <paramref name="damage"/> is health for a player and hit
        /// force for an enemy; <paramref name="fullHealth"/> is the victim's full amount of the same. A death of an
        /// actor the Anklager's blast struck a moment ago is the Anklager's and names no killer. Any other death
        /// without an attacker goes to the killer its owner named (<see cref="NoteKiller"/>), else to whoever hurt
        /// the victim last within <see cref="AnklagerWitnessRules.LastAttackerSeconds"/>. An injury without an
        /// attacker, or to a victim already dead, counts for nothing. Returns whether it is a crime, else the rule
        /// that made it none; <paramref name="judgedAttacker"/> is the attacker it was judged against.
        /// </summary>
        internal AnklagerHarmVerdict Report(AnklagerActor attacker, AnklagerActor victim, bool harmless, int damage, bool killed, float fullHealth,
            AnklagerWitnessPoint scene, double now, out AnklagerActor judgedAttacker)
        {
            judgedAttacker = attacker;
            if (_watchers.Count == 0)
                return AnklagerHarmVerdict.NoWatcher;
            if (victim.IsNone)
                return AnklagerHarmVerdict.UnknownVictim;

            // Self-harm is never a crime.
            bool selfHarm = attacker == victim;
            if (selfHarm)
                attacker = AnklagerActor.None;

            if (killed)
            {
                bool judged = _world.StruckRecently(victim);
                if (judged)
                    attacker = AnklagerActor.None;
                else if (attacker.IsNone && _killers.TryGetValue(victim, out LastHit killer) && now - killer.Time <= AnklagerWitnessRules.KillerSeconds)
                    attacker = killer.Attacker;
                else if (attacker.IsNone)
                    attacker = LastAttacker(victim, now);

                judgedAttacker = attacker;
                return Death(attacker, victim, harmless, damage, scene, now, judged, selfHarm);
            }

            if (attacker.IsNone)
                return selfHarm ? AnklagerHarmVerdict.SelfHarm : AnklagerHarmVerdict.NoAttacker;

            return _world.IsPresent(victim) ? Hurt(attacker, victim, harmless, damage, fullHealth, scene, now) : AnklagerHarmVerdict.VictimGone;
        }

        /// <summary>
        /// An enemy's owner saw <paramref name="killer"/>'s hit kill it. The owner runs that hit before it sends it,
        /// so the hit can reach the host after the death; this names the killer before the death arrives.
        /// </summary>
        internal void NoteKiller(AnklagerActor victim, AnklagerActor killer, double now)
        {
            if (_watchers.Count > 0 && victim.IsEnemy && !killer.IsNone && killer != victim)
                _killers[victim] = new LastHit(killer, now);
        }

        /// <summary>
        /// A hit on the Anklager <paramref name="owner"/>: guilt in its own ledger and the count toward Final
        /// Judgement. True when that count reached the limit and provocation may call judgement.
        /// </summary>
        internal bool Provoke(TWatcher owner, AnklagerActor attacker, float hitPoints)
        {
            Watcher watcher = Find(owner);
            if (watcher == null || attacker.IsNone || hitPoints <= 0f)
                return false;

            AnklagerWitnessSettings settings = _world.Settings;
            AnklagerWitnessRecord known = Record(watcher.Known, attacker);
            known.AddProvocation(hitPoints, AnklagerWitnessRules.SoftCap(settings));
            return settings.JudgementOnProvoke && known.ProvokeCount >= settings.ProvokeHitPoints;
        }

        /// <summary>The Anklager rebuked the actor now: a crime it perceives within <see cref="AnklagerWitnessRules.RebukeSeconds"/> weighs more.</summary>
        internal void NoteRebuke(TWatcher owner, AnklagerActor actor, double now)
        {
            Watcher watcher = Find(owner);
            if (watcher != null && !actor.IsNone)
                watcher.RebukedAt[actor] = now;
        }

        /// <summary>
        /// Clears the actor's guilt in every ledger, keeping the share of kill guilt the settings keep, and drops
        /// what is pending or heard against it.
        /// </summary>
        internal void Forgive(AnklagerActor actor)
        {
            if (actor.IsNone || _watchers.Count == 0)
                return;

            float keep = _world.Settings.AngerAfterDeath;
            if (_records.TryGetValue(actor, out AnklagerWitnessRecord record))
                record.Forgive(keep);

            for (int i = 0; i < _watchers.Count; i++)
            {
                Watcher watcher = _watchers[i];
                if (watcher.Known.TryGetValue(actor, out AnklagerWitnessRecord known))
                {
                    if (keep > 0f)
                        known.Forgive(keep);
                    else
                        watcher.Known.Remove(actor);
                }

                watcher.RebukedAt.Remove(actor);
                RemoveHeard(watcher, actor);
            }

            RemovePending(actor);
            Forgiven?.Invoke(actor);
        }

        /// <summary>Forgets everything about an actor that left the round, died as an enemy or despawned.</summary>
        internal void Forget(AnklagerActor actor)
        {
            if (actor.IsNone)
                return;

            bool hadGuilt = _records.Remove(actor);
            for (int i = 0; i < _watchers.Count; i++)
            {
                Watcher watcher = _watchers[i];
                hadGuilt |= watcher.Known.Remove(actor);
                watcher.RebukedAt.Remove(actor);
                RemoveHeard(watcher, actor);
            }

            RemovePending(actor);
            RemoveNamed(_killers, actor);
            RemoveNamed(_lastHit, actor);
            _nextWrath.Remove(actor);

            _pairScratch.Clear();
            foreach ((AnklagerActor, AnklagerActor) pair in _aggression.Keys)
            {
                if (pair.Item1 == actor || pair.Item2 == actor)
                    _pairScratch.Add(pair);
            }

            foreach ((AnklagerActor, AnklagerActor) pair in _innocence.Keys)
            {
                if (pair.Item1 == actor || pair.Item2 == actor)
                    _pairScratch.Add(pair);
            }

            foreach ((AnklagerActor, AnklagerActor) pair in _wronged)
            {
                if (pair.Item1 == actor || pair.Item2 == actor)
                    _pairScratch.Add(pair);
            }

            for (int i = 0; i < _pairScratch.Count; i++)
            {
                _aggression.Remove(_pairScratch[i]);
                _innocence.Remove(_pairScratch[i]);
                _wronged.Remove(_pairScratch[i]);
            }

            if (hadGuilt)
                Forgiven?.Invoke(actor);
        }

        /// <summary>
        /// Host time passes: due injuries become crimes at every call; every
        /// <see cref="AnklagerWitnessRules.TickSeconds"/> the guilt fades, heard crimes are confirmed or expire, and
        /// actors that left are forgotten. Several Anklagers may call it in one frame.
        /// </summary>
        internal void Tick(double now)
        {
            if (_watchers.Count == 0)
                return;

            AnklagerWitnessSettings settings = _world.Settings;
            FlushPending(now, settings);
            if (double.IsNaN(_lastTick))
            {
                _lastTick = now;
                return;
            }

            double elapsed = now - _lastTick;
            if (elapsed < AnklagerWitnessRules.TickSeconds)
                return;

            _lastTick = now;
            Decay((float)elapsed, now, settings);
            ConfirmHeard(now);
            ForgetGone();
            Prune(now);
        }

        /// <summary>The actor's guilt as this Anklager perceived it.</summary>
        internal float Score(TWatcher owner, AnklagerActor actor) => TryGetKnown(owner, actor, out AnklagerWitnessRecord known) ? known.Score : 0f;

        /// <summary>The actor's stage as this Anklager perceived it; Peaceful for an actor it holds nothing against.</summary>
        internal AnklagerStage Stage(TWatcher owner, AnklagerActor actor)
        {
            return TryGetKnown(owner, actor, out AnklagerWitnessRecord known)
                ? AnklagerWitnessRules.StageFor(known.Score, _world.Settings)
                : AnklagerStage.Peaceful;
        }

        /// <summary>Angry or higher as this Anklager perceived it, or provoked it enough to call judgement.</summary>
        internal bool IsKnownGuilty(TWatcher owner, AnklagerActor actor)
        {
            Watcher watcher = Find(owner);
            if (watcher == null || !watcher.Known.TryGetValue(actor, out AnklagerWitnessRecord known))
                return false;

            AnklagerWitnessSettings settings = _world.Settings;
            return AnklagerWitnessRules.StageFor(known.Score, settings) >= AnklagerStage.Angry
                || (settings.JudgementOnProvoke && known.ProvokeCount >= settings.ProvokeHitPoints);
        }

        internal AnklagerStage GlobalStage(AnklagerActor actor)
        {
            return _records.TryGetValue(actor, out AnklagerWitnessRecord record)
                ? AnklagerWitnessRules.StageFor(record.Score, _world.Settings)
                : AnklagerStage.Peaceful;
        }

        /// <summary>The highest stage any Anklager perceived for the actor.</summary>
        internal AnklagerStage KnownStage(AnklagerActor actor)
        {
            AnklagerStage highest = AnklagerStage.Peaceful;
            for (int i = 0; i < _watchers.Count; i++)
            {
                AnklagerStage stage = Stage(_watchers[i].Owner, actor);
                if (stage > highest)
                    highest = stage;
            }

            return highest;
        }

        internal bool TryGetRecord(AnklagerActor actor, out AnklagerWitnessRecord record) => _records.TryGetValue(actor, out record);

        internal bool TryGetKnown(TWatcher owner, AnklagerActor actor, out AnklagerWitnessRecord record)
        {
            Watcher watcher = Find(owner);
            record = null;
            return watcher != null && watcher.Known.TryGetValue(actor, out record);
        }

        /// <summary>Some Anklager sees, or senses, the actor acting at the scene now.</summary>
        internal bool IsWitnessed(AnklagerActor actor, AnklagerWitnessPoint scene)
        {
            if (actor.IsNone)
                return false;

            AnklagerWitnessSettings settings = _world.Settings;
            for (int i = 0; i < _watchers.Count; i++)
            {
                TWatcher owner = _watchers[i].Owner;
                bool seen = _world.Sees(owner, actor, AnklagerActor.None, scene);
                AnklagerWitnessSense sense = AnklagerWitnessRules.Perceive(seen, seen ? 0f : _world.DistanceTo(owner, scene), settings);
                if (sense == AnklagerWitnessSense.Seen || sense == AnklagerWitnessSense.Sensed)
                    return true;
            }

            return false;
        }

        private AnklagerHarmVerdict Hurt(AnklagerActor attacker, AnklagerActor victim, bool harmless, int damage, float fullHealth, AnklagerWitnessPoint scene, double now)
        {
            AnklagerWitnessSettings settings = _world.Settings;
            AnklagerHarmVerdict verdict = JudgeInnocence(victim, harmless, attacker, now, settings);
            bool innocent = verdict == AnklagerHarmVerdict.Crime;
            Harmed?.Invoke(new AnklagerWitnessHarm(attacker, victim, damage, false, scene, now, innocent));
            NoteAggression(victim, attacker, now);
            _lastHit[victim] = new LastHit(attacker, now);
            if (!innocent)
                return verdict;

            // The injury becomes a crime once it is due, unless its offender is one no crime is recorded for.
            for (int i = 0; i < _pending.Count; i++)
            {
                Pending pending = _pending[i];
                if (pending.Offender == attacker && pending.Victim == victim)
                {
                    _pending[i] = new Pending(attacker, victim, pending.Damage + damage, fullHealth, scene, pending.Due);
                    return Recordable(attacker, settings);
                }
            }

            _pending.Add(new Pending(attacker, victim, damage, fullHealth, scene, now + AnklagerWitnessRules.AggregationSeconds));
            return Recordable(attacker, settings);
        }

        // A death: it cancels the pending injury of the pair, may be a murder, and forgives or forgets the dead. A
        // death by the Anklager's blast is nobody else's and forgives even without ForgiveOnDeath, as in the original.
        private AnklagerHarmVerdict Death(AnklagerActor attacker, AnklagerActor victim, bool harmless, int damage, AnklagerWitnessPoint scene, double now,
            bool judged, bool selfHarm)
        {
            AnklagerWitnessSettings settings = _world.Settings;
            AnklagerHarmVerdict verdict = judged ? AnklagerHarmVerdict.Judged : selfHarm ? AnklagerHarmVerdict.SelfHarm : AnklagerHarmVerdict.NoAttacker;
            if (!attacker.IsNone)
            {
                verdict = JudgeInnocence(victim, harmless, attacker, now, settings);
                bool innocent = verdict == AnklagerHarmVerdict.Crime;
                Harmed?.Invoke(new AnklagerWitnessHarm(attacker, victim, damage, true, scene, now, innocent));
                NoteAggression(victim, attacker, now);
                RemovePending(attacker, victim);
                if (innocent)
                    verdict = Commit(attacker, victim, AnklagerCrimeKind.Murder, scene, now);
            }

            if (victim.IsEnemy)
                Forget(victim);
            else if (settings.ForgiveOnDeath || judged)
                Forgive(victim);
            return verdict;
        }

        private AnklagerHarmVerdict Commit(AnklagerActor offender, AnklagerActor victim, AnklagerCrimeKind kind, AnklagerWitnessPoint scene, double now)
        {
            AnklagerWitnessSettings settings = _world.Settings;
            AnklagerHarmVerdict verdict = Recordable(offender, settings);
            if (verdict != AnklagerHarmVerdict.Crime)
                return verdict;

            AnklagerWitnessRecord record = Record(_records, offender);
            bool repeat = now - record.LastCrime < AnklagerWitnessRules.RepeatSeconds;
            float protect = _world.ProtectMultiplier(victim);
            float multiplier = (repeat ? AnklagerWitnessRules.RepeatMultiplier : 1f) * (offender.IsEnemy ? settings.MonsterMultiplier : 1f) * protect;
            float points = BasePoints(kind, settings) * multiplier;
            record.AddCrime(kind, points, now, AnklagerWitnessRules.SoftCap(settings));
            _wronged.Add((victim, offender));

            if (++_lastCrimeId <= 0)
                _lastCrimeId = 1;

            var crime = new AnklagerWitnessCrime(offender, victim, kind, points, repeat, protect > 1f, scene, now, _lastCrimeId);
            CrimeCommitted?.Invoke(crime);
            for (int i = 0; i < _watchers.Count; i++)
                Perceive(_watchers[i], crime, settings, now);
            return verdict;
        }

        // No crime is recorded for a monster the Anklager does not judge, nor for a dead player: it is forgiven, and
        // harm that still lands after its death is not held against it.
        private AnklagerHarmVerdict Recordable(AnklagerActor offender, in AnklagerWitnessSettings settings)
        {
            if (offender.IsEnemy && (!settings.JudgeMonsters || !_world.CanBeJudged(offender)))
                return AnklagerHarmVerdict.NotJudged;
            if (offender.IsPlayer && settings.ForgiveOnDeath && !_world.IsPresent(offender))
                return AnklagerHarmVerdict.AttackerDead;
            return AnklagerHarmVerdict.Crime;
        }

        private void Perceive(Watcher watcher, in AnklagerWitnessCrime crime, in AnklagerWitnessSettings settings, double now)
        {
            bool seen = _world.Sees(watcher.Owner, crime.Offender, crime.Victim, crime.Scene);
            switch (AnklagerWitnessRules.Perceive(seen, seen ? 0f : _world.DistanceTo(watcher.Owner, crime.Scene), settings))
            {
                case AnklagerWitnessSense.Seen:
                    Learn(watcher, crime, 1f, AnklagerPerception.Seen, now);
                    break;
                case AnklagerWitnessSense.Sensed:
                    Learn(watcher, crime, AnklagerWitnessRules.SensedWeight, AnklagerPerception.Sensed, now);
                    break;
                case AnklagerWitnessSense.Heard:
                    watcher.Heard.Add(crime);
                    break;
            }
        }

        private void Learn(Watcher watcher, in AnklagerWitnessCrime crime, float weight, AnklagerPerception perception, double now)
        {
            AnklagerWitnessSettings settings = _world.Settings;
            AnklagerWitnessRecord known = Record(watcher.Known, crime.Offender);
            AnklagerStage before = AnklagerWitnessRules.StageFor(known.Score, settings);
            float points = crime.Points;
            if (watcher.RebukedAt.TryGetValue(crime.Offender, out double rebukedAt) && now - rebukedAt < AnklagerWitnessRules.RebukeSeconds)
                points += AnklagerWitnessRules.RebukeBonus;

            known.AddCrime(crime.Kind, points * weight, now, AnklagerWitnessRules.SoftCap(settings));
            if (before < AnklagerStage.Furious && AnklagerWitnessRules.StageFor(known.Score, settings) >= AnklagerStage.Furious)
                AnnounceWrath(crime.Offender, now);

            CrimePerceived?.Invoke(watcher.Owner, crime, weight, perception);
        }

        private void AnnounceWrath(AnklagerActor offender, double now)
        {
            if (_nextWrath.TryGetValue(offender, out double next) && now < next)
                return;

            _nextWrath[offender] = now + AnklagerChatLines.WrathCooldownSeconds;
            Wrath?.Invoke(offender);
        }

        // The innocence rules in the original's order: Crime when the victim is innocent against the offender, else
        // the rule that says it is not. A victim may be innocent when it is crew the Anklager protects or a harmless
        // creature.
        private AnklagerHarmVerdict JudgeInnocence(AnklagerActor victim, bool harmless, AnklagerActor offender, double now, in AnklagerWitnessSettings settings)
        {
            bool candidate = victim.IsPlayer ? settings.ProtectCrew : victim.IsEnemy && harmless;
            return candidate ? InnocenceNow(victim, offender, now) : AnklagerHarmVerdict.NotProtected;
        }

        // Innocence of a candidate is judged at the offender's first hit and kept for a while, so a victim that turns
        // on its attacker because it is attacked does not excuse the attack. Self-defence always counts, and so does
        // stopping a harmless creature that attacked a crew member: neither is kept.
        private AnklagerHarmVerdict InnocenceNow(AnklagerActor victim, AnklagerActor offender, double now)
        {
            if (AttackedFirst(victim, offender, now))
                return AnklagerHarmVerdict.SelfDefence;
            if (victim.IsEnemy && AttackedCrew(victim, now))
                return AnklagerHarmVerdict.StoppedAttacker;

            (AnklagerActor, AnklagerActor) pair = (victim, offender);
            if (_innocence.TryGetValue(pair, out Innocence snapshot)
                && (now - snapshot.Since < AnklagerWitnessRules.InnocenceSnapshotSeconds || _wronged.Contains(pair)))
            {
                return snapshot.Value ? AnklagerHarmVerdict.Crime : AnklagerHarmVerdict.VictimGuilty;
            }

            bool innocent = !offender.IsNone && victim != offender && GlobalStage(victim) < AnklagerStage.Angry;
            _innocence[pair] = new Innocence(innocent, now);
            return innocent ? AnklagerHarmVerdict.Crime : AnklagerHarmVerdict.VictimGuilty;
        }

        // A blow starts a fight unless the victim wronged the attacker before or attacked it first: a defender is
        // not the aggressor.
        private void NoteAggression(AnklagerActor victim, AnklagerActor attacker, double now)
        {
            if (_wronged.Contains((attacker, victim)) || AttackedFirst(victim, attacker, now))
                return;

            _aggression[(attacker, victim)] = now;
        }

        private bool AttackedFirst(AnklagerActor victim, AnklagerActor offender, double now)
        {
            return _aggression.TryGetValue((victim, offender), out double at) && now - at < AnklagerWitnessRules.SelfDefenceSeconds;
        }

        // The creature started a fight with a crew member within the self-defence time: anyone may stop it.
        private bool AttackedCrew(AnklagerActor creature, double now)
        {
            foreach (KeyValuePair<(AnklagerActor, AnklagerActor), double> entry in _aggression)
            {
                if (entry.Key.Item1 == creature && entry.Key.Item2.IsPlayer && now - entry.Value < AnklagerWitnessRules.SelfDefenceSeconds)
                    return true;
            }

            return false;
        }

        private AnklagerActor LastAttacker(AnklagerActor victim, double at)
        {
            return _lastHit.TryGetValue(victim, out LastHit hit) && at - hit.Time <= AnklagerWitnessRules.LastAttackerSeconds
                ? hit.Attacker
                : AnklagerActor.None;
        }

        private void FlushPending(double now, in AnklagerWitnessSettings settings)
        {
            for (int i = 0; i < _pending.Count;)
            {
                Pending pending = _pending[i];
                if (pending.Due > now)
                {
                    i++;
                    continue;
                }

                _pending.RemoveAt(i);
                // A victim that died meanwhile counts as a death, not as this injury.
                if (!_world.IsPresent(pending.Victim))
                    continue;

                bool serious = pending.Damage >= AnklagerWitnessRules.SeriousDamage(pending.Victim.IsPlayer, pending.FullHealth);
                Commit(pending.Offender, pending.Victim, serious ? AnklagerCrimeKind.SeriousInjury : AnklagerCrimeKind.Injury, pending.Scene, now);
            }
        }

        private void Decay(float seconds, double now, in AnklagerWitnessSettings settings)
        {
            foreach (AnklagerWitnessRecord record in _records.Values)
                record.Decay(seconds, now, settings);

            for (int i = 0; i < _watchers.Count; i++)
            {
                foreach (AnklagerWitnessRecord known in _watchers[i].Known.Values)
                    known.Decay(seconds, now, settings);
            }
        }

        // A heard crime counts once its culprit is seen near the scene, and expires unconfirmed.
        private void ConfirmHeard(double now)
        {
            for (int w = 0; w < _watchers.Count; w++)
            {
                Watcher watcher = _watchers[w];
                _confirmed.Clear();
                for (int i = watcher.Heard.Count - 1; i >= 0; i--)
                {
                    AnklagerWitnessCrime crime = watcher.Heard[i];
                    if (now - crime.Time > AnklagerWitnessRules.HeardSeconds || !_world.IsPresent(crime.Offender))
                    {
                        watcher.Heard.RemoveAt(i);
                    }
                    else if (_world.SeesNear(watcher.Owner, crime.Offender, crime.Scene, AnklagerWitnessRules.HeardConfirmMetres))
                    {
                        watcher.Heard.RemoveAt(i);
                        _confirmed.Add(crime);
                    }
                }

                for (int i = _confirmed.Count - 1; i >= 0; i--)
                    Learn(watcher, _confirmed[i], AnklagerWitnessRules.HeardWeight, AnklagerPerception.HeardAndConfirmed, now);
            }
        }

        // An actor that left is forgotten everywhere, also where it appears only as a victim or an aggressor, so a
        // later player in its slot or an enemy given its id starts clean.
        private void ForgetGone()
        {
            _gone.Clear();
            _checked.Clear();
            foreach (AnklagerActor actor in _records.Keys)
                NoteIfGone(actor);
            for (int i = 0; i < _watchers.Count; i++)
            {
                foreach (AnklagerActor actor in _watchers[i].Known.Keys)
                    NoteIfGone(actor);
            }

            foreach (KeyValuePair<AnklagerActor, LastHit> entry in _lastHit)
            {
                NoteIfGone(entry.Key);
                NoteIfGone(entry.Value.Attacker);
            }

            foreach (KeyValuePair<AnklagerActor, LastHit> entry in _killers)
            {
                NoteIfGone(entry.Key);
                NoteIfGone(entry.Value.Attacker);
            }

            for (int i = 0; i < _watchers.Count; i++)
            {
                Watcher watcher = _watchers[i];
                foreach (AnklagerActor actor in watcher.RebukedAt.Keys)
                    NoteIfGone(actor);
                for (int h = 0; h < watcher.Heard.Count; h++)
                {
                    NoteIfGone(watcher.Heard[h].Offender);
                    NoteIfGone(watcher.Heard[h].Victim);
                }
            }

            foreach ((AnklagerActor, AnklagerActor) pair in _aggression.Keys)
                NoteIfGone(pair);
            foreach ((AnklagerActor, AnklagerActor) pair in _innocence.Keys)
                NoteIfGone(pair);
            foreach ((AnklagerActor, AnklagerActor) pair in _wronged)
                NoteIfGone(pair);
            for (int i = 0; i < _pending.Count; i++)
            {
                NoteIfGone(_pending[i].Offender);
                NoteIfGone(_pending[i].Victim);
            }

            for (int i = 0; i < _gone.Count; i++)
                Forget(_gone[i]);
        }

        private void NoteIfGone((AnklagerActor, AnklagerActor) pair)
        {
            NoteIfGone(pair.Item1);
            NoteIfGone(pair.Item2);
        }

        private void NoteIfGone(AnklagerActor actor)
        {
            if (_checked.Add(actor) && _world.IsGone(actor))
                _gone.Add(actor);
        }

        // Drops what no rule can read any more, so the tables do not grow over a round.
        private void Prune(double now)
        {
            _pairScratch.Clear();
            foreach (KeyValuePair<(AnklagerActor, AnklagerActor), double> entry in _aggression)
            {
                if (now - entry.Value >= AnklagerWitnessRules.SelfDefenceSeconds)
                    _pairScratch.Add(entry.Key);
            }

            for (int i = 0; i < _pairScratch.Count; i++)
                _aggression.Remove(_pairScratch[i]);

            _pairScratch.Clear();
            foreach (KeyValuePair<(AnklagerActor, AnklagerActor), Innocence> entry in _innocence)
            {
                if (now - entry.Value.Since >= AnklagerWitnessRules.InnocenceSnapshotSeconds && !_wronged.Contains(entry.Key))
                    _pairScratch.Add(entry.Key);
            }

            for (int i = 0; i < _pairScratch.Count; i++)
                _innocence.Remove(_pairScratch[i]);

            _actorScratch.Clear();
            foreach (KeyValuePair<AnklagerActor, LastHit> entry in _lastHit)
            {
                if (now - entry.Value.Time > AnklagerWitnessRules.LastAttackerSeconds)
                    _actorScratch.Add(entry.Key);
            }

            for (int i = 0; i < _actorScratch.Count; i++)
                _lastHit.Remove(_actorScratch[i]);

            _actorScratch.Clear();
            foreach (KeyValuePair<AnklagerActor, LastHit> entry in _killers)
            {
                if (now - entry.Value.Time > AnklagerWitnessRules.KillerSeconds)
                    _actorScratch.Add(entry.Key);
            }

            for (int i = 0; i < _actorScratch.Count; i++)
                _killers.Remove(_actorScratch[i]);

            _actorScratch.Clear();
            foreach (KeyValuePair<AnklagerActor, double> entry in _nextWrath)
            {
                if (now >= entry.Value)
                    _actorScratch.Add(entry.Key);
            }

            for (int i = 0; i < _actorScratch.Count; i++)
                _nextWrath.Remove(_actorScratch[i]);

            for (int w = 0; w < _watchers.Count; w++)
            {
                Dictionary<AnklagerActor, double> rebukedAt = _watchers[w].RebukedAt;
                _actorScratch.Clear();
                foreach (KeyValuePair<AnklagerActor, double> entry in rebukedAt)
                {
                    if (now - entry.Value >= AnklagerWitnessRules.RebukeSeconds)
                        _actorScratch.Add(entry.Key);
                }

                for (int i = 0; i < _actorScratch.Count; i++)
                    rebukedAt.Remove(_actorScratch[i]);
            }
        }

        // Drops the actor's entry and every entry that names it as the attacker.
        private void RemoveNamed(Dictionary<AnklagerActor, LastHit> table, AnklagerActor actor)
        {
            table.Remove(actor);
            _actorScratch.Clear();
            foreach (KeyValuePair<AnklagerActor, LastHit> entry in table)
            {
                if (entry.Value.Attacker == actor)
                    _actorScratch.Add(entry.Key);
            }

            for (int i = 0; i < _actorScratch.Count; i++)
                table.Remove(_actorScratch[i]);
        }

        private void RemovePending(AnklagerActor offender, AnklagerActor victim)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Offender == offender && _pending[i].Victim == victim)
                    _pending.RemoveAt(i);
            }
        }

        private void RemovePending(AnklagerActor actor)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Offender == actor || _pending[i].Victim == actor)
                    _pending.RemoveAt(i);
            }
        }

        private static void RemoveHeard(Watcher watcher, AnklagerActor offender)
        {
            for (int i = watcher.Heard.Count - 1; i >= 0; i--)
            {
                if (watcher.Heard[i].Offender == offender)
                    watcher.Heard.RemoveAt(i);
            }
        }

        private Watcher Find(TWatcher owner)
        {
            for (int i = 0; i < _watchers.Count; i++)
            {
                if (ReferenceEquals(_watchers[i].Owner, owner))
                    return _watchers[i];
            }

            return null;
        }

        private static AnklagerWitnessRecord Record(Dictionary<AnklagerActor, AnklagerWitnessRecord> records, AnklagerActor actor)
        {
            if (!records.TryGetValue(actor, out AnklagerWitnessRecord record))
            {
                record = new AnklagerWitnessRecord();
                records.Add(actor, record);
            }

            return record;
        }

        private static float BasePoints(AnklagerCrimeKind kind, in AnklagerWitnessSettings settings)
        {
            return kind == AnklagerCrimeKind.Murder ? settings.ScoreMurder
                : kind == AnklagerCrimeKind.SeriousInjury ? settings.ScoreSeriousInjury
                : settings.ScoreInjury;
        }

        /// <summary>One Anklager's own ledger.</summary>
        private sealed class Watcher
        {
            internal readonly TWatcher Owner;
            internal readonly Dictionary<AnklagerActor, AnklagerWitnessRecord> Known = new Dictionary<AnklagerActor, AnklagerWitnessRecord>();
            internal readonly Dictionary<AnklagerActor, double> RebukedAt = new Dictionary<AnklagerActor, double>();
            /// <summary>Crimes it heard and has not yet confirmed.</summary>
            internal readonly List<AnklagerWitnessCrime> Heard = new List<AnklagerWitnessCrime>();

            internal Watcher(TWatcher owner)
            {
                Owner = owner;
            }

            internal void Clear()
            {
                Known.Clear();
                RebukedAt.Clear();
                Heard.Clear();
            }
        }

        private readonly struct Pending
        {
            internal readonly AnklagerActor Offender;
            internal readonly AnklagerActor Victim;
            internal readonly int Damage;
            internal readonly float FullHealth;
            internal readonly AnklagerWitnessPoint Scene;
            internal readonly double Due;

            internal Pending(AnklagerActor offender, AnklagerActor victim, int damage, float fullHealth, AnklagerWitnessPoint scene, double due)
            {
                Offender = offender;
                Victim = victim;
                Damage = damage;
                FullHealth = fullHealth;
                Scene = scene;
                Due = due;
            }
        }

        private readonly struct Innocence
        {
            internal readonly bool Value;
            internal readonly double Since;

            internal Innocence(bool value, double since)
            {
                Value = value;
                Since = since;
            }
        }

        private readonly struct LastHit
        {
            internal readonly AnklagerActor Attacker;
            internal readonly double Time;

            internal LastHit(AnklagerActor attacker, double time)
            {
                Attacker = attacker;
                Time = time;
            }
        }
    }
}
