using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The ledger and the witness stream the other parts see, over the pure <see cref="AnklagerWitnessLedger{TWatcher}"/>
    /// with the game's answers: config, presence, sight through the watcher seam, favor. It exists on every machine;
    /// only the host registers Anklagers in it, so on a client it holds nothing and raises nothing.
    /// </summary>
    internal sealed class AnklagerWitnessService : IAnklagerLedger, IAnklagerWitness, IAnklagerWitnessWorld<AnklagerAI>
    {
        /// <summary>A player's full health, against which its serious injury is measured.</summary>
        internal const float PlayerFullHealth = 100f;

        private readonly AnklagerWitnessLedger<AnklagerAI> _ledger;
        private readonly AnklagerWitnessHarmlessList _harmless = new AnklagerWitnessHarmlessList();
        private AnklagerWitnessSettings _settings;

        internal AnklagerWitnessService()
        {
            RefreshSettings();
            _ledger = new AnklagerWitnessLedger<AnklagerAI>(this);
            _ledger.Harmed += RaiseHarmed;
            _ledger.CrimeCommitted += RaiseCrimeCommitted;
            _ledger.CrimePerceived += RaiseCrimePerceived;
            _ledger.Forgiven += RaiseForgiven;
            _ledger.Wrath += AnnounceWrath;
        }

        public event Action<AnklagerHarm> Harmed;

        public event Action<AnklagerCrime> CrimeCommitted;

        public event Action<AnklagerAI, AnklagerCrime> CrimePerceived;

        public event Action<AnklagerActor> Forgiven;

        AnklagerWitnessSettings IAnklagerWitnessWorld<AnklagerAI>.Settings => _settings;

        private static double Now => NetworkManager.Singleton != null ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

        public float Score(AnklagerAI anklager, AnklagerActor actor) => _ledger.Score(anklager, actor);

        public AnklagerStage Stage(AnklagerAI anklager, AnklagerActor actor) => _ledger.Stage(anklager, actor);

        public bool IsKnownGuilty(AnklagerAI anklager, AnklagerActor actor) => _ledger.IsKnownGuilty(anklager, actor);

        public AnklagerStage GlobalStage(AnklagerActor actor) => _ledger.GlobalStage(actor);

        public AnklagerStage KnownStage(AnklagerActor actor) => _ledger.KnownStage(actor);

        public void NoteRebuke(AnklagerAI anklager, AnklagerActor actor) => _ledger.NoteRebuke(anklager, actor, Now);

        public void Forgive(AnklagerActor actor) => _ledger.Forgive(actor);

        public bool IsWitnessed(AnklagerActor actor, Vector3 scene) => _ledger.IsWitnessed(actor, Point(scene));

        /// <summary>Host: a spawned Anklager starts its own ledger.</summary>
        internal void HostAddWatcher(AnklagerAI anklager)
        {
            RefreshSettings();
            _ledger.AddWatcher(anklager);
        }

        /// <summary>Any machine, at the Anklager's shutdown; with the last one gone the host forgets everything.</summary>
        internal void RemoveWatcher(AnklagerAI anklager) => _ledger.RemoveWatcher(anklager);

        /// <summary>Host, every frame of every Anklager: the ledger reads the config again and lets time pass.</summary>
        internal void HostTick()
        {
            RefreshSettings();
            _ledger.Tick(Now);
        }

        /// <summary>
        /// Host: one harm into the stream. <paramref name="harmless"/>: the victim is an enemy on the harmless list.
        /// <paramref name="damage"/> is health for a player and hit force for an enemy; <paramref name="fullHealth"/>
        /// is the victim's full amount of the same; <paramref name="scene"/> is the centre of the victim's body. With
        /// <c>DebugLogs</c> a report that is no crime logs the rule that made it none.
        /// </summary>
        internal void HostReport(AnklagerActor attacker, AnklagerActor victim, bool harmless, int damage, bool killed, float fullHealth, Vector3 scene)
        {
            AnklagerHarmVerdict verdict = _ledger.Report(attacker, victim, harmless, damage, killed, fullHealth, Point(scene), Now, out AnklagerActor judged);
            if (verdict != AnklagerHarmVerdict.Crime)
                LogNoCrime(judged, victim, killed, verdict);
        }

        /// <summary>Host, with <c>DebugLogs</c>: a harm report that is no crime, and why.</summary>
        internal static void LogNoCrime(AnklagerActor attacker, AnklagerActor victim, bool killed, AnklagerHarmVerdict verdict)
        {
            if (Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {AnklagerWitnessRules.NoCrimeLine(attacker, victim, killed, verdict)}");
        }

        /// <summary>Host: its own run of the enemy's killing hit names <paramref name="killer"/>; the death report follows.</summary>
        internal void HostNoteKiller(AnklagerActor victim, AnklagerActor killer) => _ledger.NoteKiller(victim, killer, Now);

        /// <summary>
        /// Host: a client names <paramref name="killer"/> as the player whose hit killed the enemy. It is taken only
        /// as <see cref="AnklagerWitnessRules.AcceptsKiller"/> allows.
        /// </summary>
        internal void HostReceiveKiller(AnklagerActor victim, AnklagerActor killer, bool senderIsKiller, bool senderOwnsVictim)
        {
            if (AnklagerWitnessRules.AcceptsKiller(killer, senderIsKiller, senderOwnsVictim))
                _ledger.NoteKiller(victim, killer, Now);
        }

        /// <summary>Host: hit points dealt to an Anklager. True when the attacker has provoked judgement.</summary>
        internal bool HostProvoke(AnklagerAI anklager, AnklagerActor attacker, int hitPoints) => _ledger.Provoke(anklager, attacker, hitPoints);

        /// <summary>Round boundary, every machine.</summary>
        internal void ResetRound() => _ledger.Clear();

        /// <summary>An enemy whose type is on the config's harmless list: an innocent until it attacks first.</summary>
        public bool IsHarmlessCreature(AnklagerActor actor)
        {
            EnemyAI enemy = AnklagerActors.Enemy(actor);
            return enemy != null && enemy.enemyType != null && _harmless.Contains(Plugin.ModConfig.HarmlessCreatures.Value, enemy.enemyType.enemyName);
        }

        /// <summary>The centre of the actor's body, or <paramref name="fallback"/> when it is gone.</summary>
        internal static Vector3 Centre(AnklagerActor actor, Vector3 fallback)
        {
            return AnklagerActors.TryGetPoints(actor, out _, out Vector3 centre, out _) ? centre : fallback;
        }

        public bool IsPresent(AnklagerActor actor) => AnklagerActors.IsPresent(actor);

        public bool IsGone(AnklagerActor actor)
        {
            if (actor.IsEnemy)
                return AnklagerActors.Enemy(actor) == null;

            // A dead player keeps its slot; one that disconnected is neither controlled nor dead.
            PlayerControllerB player = AnklagerActors.Player(actor);
            return player == null || (!player.isPlayerControlled && !player.isPlayerDead);
        }

        public float ProtectMultiplier(AnklagerActor victim) => AnklagerSeams.Favor.ProtectMultiplier(victim);

        /// <summary>
        /// It sees the offender within the witness distance; or it sees the victim or the scene within that
        /// distance while the offender stands near the scene with nothing solid between them.
        /// </summary>
        public bool Sees(AnklagerAI anklager, AnklagerActor offender, AnklagerActor victim, AnklagerWitnessPoint scene)
        {
            if (anklager == null || anklager.Eyes == null || !AnklagerActors.TryGetPoints(offender, out Vector3 offenderEyes, out _, out Vector3 offenderFeet))
                return false;

            Vector3 eye = anklager.Eyes.position;
            Vector3 place = Vector(scene);
            float reach = _settings.WitnessDistance;
            IAnklagerWatcher watcher = AnklagerSeams.Watcher;
            if (Vector3.Distance(eye, offenderEyes) <= reach && watcher.CanSee(anklager, offender))
                return true;

            StartOfRound round = StartOfRound.Instance;
            return round != null
                && Vector3.Distance(eye, place) <= reach
                && Vector3.Distance(offenderFeet, place) < AnklagerWitnessRules.SceneReachMetres
                && ((!victim.IsNone && watcher.CanSee(anklager, victim)) || watcher.CanSee(anklager, place))
                && !Physics.Linecast(eye, offenderEyes, round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
        }

        public float DistanceTo(AnklagerAI anklager, AnklagerWitnessPoint scene)
        {
            return anklager != null ? Vector3.Distance(anklager.transform.position, Vector(scene)) : float.PositiveInfinity;
        }

        public bool SeesNear(AnklagerAI anklager, AnklagerActor offender, AnklagerWitnessPoint scene, float radius)
        {
            return anklager != null
                && AnklagerActors.TryGetPoints(offender, out _, out _, out Vector3 feet)
                && Vector3.Distance(feet, Vector(scene)) < radius
                && AnklagerSeams.Watcher.CanSee(anklager, offender);
        }

        public bool StruckRecently(AnklagerActor actor) => AnklagerSeams.Judgement.StruckRecently(actor);

        public bool CanBeJudged(AnklagerActor actor) => AnklagerSeams.Judgement.CanBeJudged(actor);

        private void RefreshSettings()
        {
            AnklagerConfig config = Plugin.ModConfig;
            _settings = new AnklagerWitnessSettings
            {
                ScoreInjury = config.ScoreInjury.Value,
                ScoreSeriousInjury = config.ScoreSeriousInjury.Value,
                ScoreMurder = config.ScoreMurder.Value,
                ThresholdSuspicious = config.ThresholdSuspicious.Value,
                ThresholdAngry = config.ThresholdAngry.Value,
                ThresholdFurious = config.ThresholdFurious.Value,
                ThresholdJudgement = config.ThresholdJudgement.Value,
                DecayPerMinute = config.AngerDecayPerMinute.Value,
                MurderMemorySeconds = config.MurderMemorySeconds.Value,
                ForgiveOnDeath = config.ForgiveOnDeath.Value,
                AngerAfterDeath = config.AngerAfterDeath.Value,
                MonsterMultiplier = config.MonsterGuiltMultiplier.Value,
                ProtectCrew = config.ProtectCrew.Value,
                JudgeMonsters = config.JudgeMonsters.Value,
                WitnessDistance = config.WitnessDistance.Value,
                Supernatural = config.SupernaturalDetection.Value,
                SupernaturalRadius = config.SupernaturalRadius.Value,
                JudgementOnProvoke = config.JudgementOnProvoke.Value,
                ProvokeHitPoints = config.ProvokeHitPoints.Value,
            };
        }

        private void RaiseHarmed(AnklagerWitnessHarm harm)
        {
            if (Harmed != null)
                Raise(Harmed, new AnklagerHarm(harm.Attacker, harm.Victim, harm.Damage, harm.Killed, Vector(harm.Scene), harm.Time, harm.Innocent), "Witness.Harmed");
        }

        private void RaiseCrimeCommitted(AnklagerWitnessCrime crime)
        {
            if (Plugin.ModConfig.DebugLogs.Value && _ledger.TryGetRecord(crime.Offender, out AnklagerWitnessRecord record))
            {
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {crime.Offender} {crime.Kind} of {crime.Victim}: +{crime.Points:0.##} guilt, now {record.Score:0.##} "
                    + $"({AnklagerWitnessRules.StageFor(record.Score, _settings)}; {record.Murders} murders, {record.Injuries} injuries).");
            }

            if (CrimeCommitted != null)
                Raise(CrimeCommitted, Crime(crime, 0f, AnklagerPerception.None), "Witness.CrimeCommitted");
        }

        private void RaiseCrimePerceived(AnklagerAI anklager, AnklagerWitnessCrime crime, float weight, AnklagerPerception perception)
        {
            if (Plugin.ModConfig.DebugLogs.Value)
            {
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Anklager {anklager.NetworkObjectId} took {weight:0.##} of {crime.Offender}'s {crime.Kind} ({perception}): "
                    + $"{_ledger.Score(anklager, crime.Offender):0.##} ({_ledger.Stage(anklager, crime.Offender)}).");
            }

            Action<AnklagerAI, AnklagerCrime> handlers = CrimePerceived;
            if (handlers == null)
                return;

            AnklagerCrime value = Crime(crime, weight, perception);
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try { ((Action<AnklagerAI, AnklagerCrime>)handler)(anklager, value); }
                catch (Exception e) { AnklagerAI.Fault("Witness.CrimePerceived", e); }
            }
        }

        private void RaiseForgiven(AnklagerActor actor)
        {
            if (Forgiven != null)
                Raise(Forgiven, actor, "Witness.Forgiven");
        }

        private static void AnnounceWrath(AnklagerActor actor)
        {
            string name = AnklagerActors.Name(actor);
            if (name != null)
                AnklagerChat.Send(AnklagerChatLines.Wrath(name));
        }

        // Each subscriber is guarded on its own, so one part's fault does not keep the event from the others.
        private static void Raise<T>(Action<T> handlers, T value, string site)
        {
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try { ((Action<T>)handler)(value); }
                catch (Exception e) { AnklagerAI.Fault(site, e); }
            }
        }

        // CrimeCommitted and every CrimePerceived of one crime carry its one time, place and id.
        private static AnklagerCrime Crime(in AnklagerWitnessCrime crime, float weight, AnklagerPerception perception)
        {
            return new AnklagerCrime(crime.Offender, crime.Victim, crime.Kind, crime.Points, crime.Repeat, crime.VictimFavored, Vector(crime.Scene), crime.Time, weight, crime.Id, perception);
        }

        private static AnklagerWitnessPoint Point(Vector3 vector) => new AnklagerWitnessPoint(vector.x, vector.y, vector.z);

        private static Vector3 Vector(AnklagerWitnessPoint point) => new Vector3(point.X, point.Y, point.Z);
    }
}
