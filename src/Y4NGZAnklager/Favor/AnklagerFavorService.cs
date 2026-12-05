using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The favor part on the host: the ledger of whom the Anklager likes, fed by the harm stream and by the
    /// favor tick of every live Anklager, and the chat lines about it. The heal itself and the bless run in
    /// <c>AnklagerAI.Favor.cs</c>. Every member but the seam's answers is host only.
    /// </summary>
    internal sealed class AnklagerFavorService : IAnklagerFavor
    {
        private readonly AnklagerFavorLedger _ledger = new AnklagerFavorLedger();
        private readonly AnklagerFavorDeeds _deeds = new AnklagerFavorDeeds(new SpawnedEnemies());
        private readonly System.Random _random = new System.Random();
        private readonly List<AnklagerActor> _liked = new List<AnklagerActor>();
        private readonly List<string> _names = new List<string>();
        private readonly List<AnklagerFavorChange> _changes = new List<AnklagerFavorChange>();
        /// <summary>Players whose health the host's copy may overstate since they turned critical.</summary>
        private readonly HashSet<AnklagerActor> _healthUnknown = new HashSet<AnklagerActor>();
        private int _tickedFrame = -1;

        public AnklagerFavorTier Tier(AnklagerActor actor)
        {
            ReadSettings();
            return _ledger.Tier(actor);
        }

        public float ProtectMultiplier(AnklagerActor victim)
        {
            ReadSettings();
            return _ledger.ProtectMultiplier(victim);
        }

        /// <summary>At plugin load, after the witness seam is in place: listens to the harm stream, which only the host raises.</summary>
        internal void Listen(IAnklagerWitness witness)
        {
            witness.Harmed += OnHarmed;
            witness.CrimeCommitted += OnCrime;
        }

        /// <summary>
        /// Host, every frame from every live Anklager; runs once a frame: clean conduct, healing and the reminder.
        /// The fights and wrongs are pruned with favor off too, as the crimes that make them still arrive.
        /// </summary>
        internal void HostTick()
        {
            if (_tickedFrame == Time.frameCount)
                return;

            _tickedFrame = Time.frameCount;
            double now = Now();
            bool conduct = _ledger.ConductTick(now);
            bool heal = _ledger.HealTick(now);
            bool remind = _ledger.RemindTick(now);
            if (conduct)
                _deeds.Prune(now);
            if ((!conduct && !heal && !remind) || !Plugin.ModConfig.FavorEnabled.Value)
                return;

            ReadSettings();
            if (conduct)
                RewardConduct(now);
            if (heal)
                OfferHeals(now);
            if (remind)
                Remind();
        }

        /// <summary>
        /// Host, when the healed player's machine answered <paramref name="request"/> with its real
        /// <paramref name="health"/> after restoring <paramref name="healed"/>. Only the answer to the player's open
        /// request counts, and only while the player is still alive and controlled. Every machine then takes the
        /// real health. Nothing restored lets the player be healed at the next chance; otherwise every machine also
        /// shows the bless and the mends line goes out unless it went out for this player in the last 45 s.
        /// </summary>
        internal void HostHealed(AnklagerAI healer, PlayerControllerB player, int request, int health, int healed)
        {
            AnklagerActor actor = AnklagerActors.From(player);
            if (!_ledger.TakeHealAnswer(actor, request))
                return;

            _healthUnknown.Remove(actor);
            if (!player.isPlayerControlled || player.isPlayerDead)
                return;

            if (healed <= 0)
            {
                _ledger.CancelHealCooldown(actor);
                healer.FavorHostShowHealth(player, health, false);
                return;
            }

            healer.FavorHostShowHealth(player, health, true);
            if (_ledger.TakeMendsLine(actor, Now()))
                AnklagerChat.Send(AnklagerChatLines.Mends(player.playerUsername));
            if (Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Healed {player.playerUsername} by {healed} to {health}.");
        }

        /// <summary>
        /// Host: the player turned critical on its own machine, which sends no health with it, so the host's copy may
        /// stay above the real value even after the critical state ends. The player counts as injured until a heal's
        /// answer brings the real value.
        /// </summary>
        internal void HostHealthUnknown(PlayerControllerB player) => _healthUnknown.Add(AnklagerActors.From(player));

        /// <summary>Host, when a player leaves: a later player in the slot starts clean.</summary>
        internal void HostForget(AnklagerActor actor)
        {
            _ledger.Forget(actor);
            _deeds.Forget(actor);
            _healthUnknown.Remove(actor);
        }

        /// <summary>Round boundary, on every machine: every record, clock and scratch list goes.</summary>
        internal void Reset()
        {
            _ledger.Clear();
            _deeds.Clear();
            _healthUnknown.Clear();
            _liked.Clear();
            _names.Clear();
            _changes.Clear();
            _tickedFrame = -1;
        }

        private void OnHarmed(AnklagerHarm harm)
        {
            ReadSettings();
            if (!_ledger.Settings.Enabled)
                return;

            double now = Now();
            bool victimHarmless = AnklagerSeams.Witness.IsHarmlessCreature(harm.Victim);
            _deeds.NoteHarm(harm.Attacker, harm.Victim, harm.Victim.IsPlayer || victimHarmless, now);
            if (!harm.Killed || !harm.Attacker.IsPlayer)
                return;

            bool monster = harm.Victim.IsEnemy && !victimHarmless;
            var sight = new SightAt(harm.Position);
            float points = _deeds.Credit(harm.Attacker, harm.Victim, harm.Innocent, Angered(harm.Victim), monster, now, _ledger.Settings.Deed, ref sight);
            if (points <= 0f)
                return;

            if (Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Favor {AnklagerActors.Name(harm.Attacker)} +{points:0.#} for a kill.");
            Announce(_ledger.Add(harm.Attacker, points));
        }

        // A crime costs favor and restarts clean conduct even while favor is off; only the lines wait for it.
        private void OnCrime(AnklagerCrime crime)
        {
            ReadSettings();
            double now = Now();
            _deeds.NoteCrime(crime.Offender, crime.Victim);
            AnklagerFavorChange change = _ledger.Crime(crime.Offender, crime.Kind, now);
            if (!_ledger.Settings.Enabled)
                return;

            Announce(change);
            if (!_ledger.OutrageDue(crime.Victim, now) || !AnklagerSeams.Witness.IsWitnessed(crime.Offender, crime.Position))
                return;

            string offender = AnklagerActors.Name(crime.Offender);
            string victim = AnklagerActors.Name(crime.Victim);
            if (offender == null || victim == null)
                return;

            _ledger.NoteOutrage(crime.Victim, now);
            AnklagerChat.Send(AnklagerChatLines.DaresToHarm(offender, victim));
        }

        // Every 10 s: each living player at Peaceful with no crime for two minutes gains a step while an Anklager
        // perceives it where it stands; then every tier follows a changed threshold.
        private void RewardConduct(double now)
        {
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            for (int slot = 0; players != null && slot < players.Length; slot++)
            {
                PlayerControllerB player = players[slot];
                if (player == null)
                    continue;

                AnklagerActor actor = AnklagerActor.Player(slot);
                var sight = new SightAt(player.transform.position);
                bool alive = player.isPlayerControlled && !player.isPlayerDead;
                Announce(_ledger.Conduct(actor, alive, AnklagerSeams.Ledger.GlobalStage(actor), now, ref sight));
            }

            _ledger.Retier(_changes);
            for (int i = 0; i < _changes.Count; i++)
                Announce(_changes[i]);
        }

        // Every 2 s: each liked, injured, living player off cooldown has a 35 % chance; the nearest Anklager in
        // range that sees it sends the heal to the player's machine and the cooldown starts.
        private void OfferHeals(double now)
        {
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            for (int slot = 0; players != null && slot < players.Length; slot++)
            {
                PlayerControllerB player = players[slot];
                AnklagerActor actor = AnklagerActor.Player(slot);
                if (player == null || !player.isPlayerControlled || player.isPlayerDead || !_ledger.HealDue(actor, now)
                    || !Injured(player) || !AnklagerFavorLedger.RollsHeal(_random.NextDouble()))
                {
                    continue;
                }

                var candidates = new HealerCandidates(actor, player.transform.position);
                int healer = AnklagerFavorLedger.NearestHealer(ref candidates);
                if (healer < 0)
                    continue;

                int request = _ledger.StartHeal(actor, now);
                AnklagerAI.Live[healer].FavorHostHeal(player, _ledger.Settings.HealAmount, request);
            }
        }

        // Every 300 s while anyone is liked: the names of everyone it watches over.
        private void Remind()
        {
            _ledger.Liked(_liked);
            _names.Clear();
            for (int i = 0; i < _liked.Count; i++)
            {
                string name = AnklagerActors.Name(_liked[i]);
                if (name != null)
                    _names.Add(name);
            }

            AnklagerChat.Send(AnklagerChatLines.WatchesOver(_names));
        }

        // A tier change says so in the chat; a rise also sounds the bless softly from the Anklager nearest the player.
        private void Announce(in AnklagerFavorChange change)
        {
            if (change.New == change.Old)
                return;

            AnklagerChat.Send(change.Line(AnklagerActors.Name(change.Actor)));
            if (!change.Rose)
                return;

            PlayerControllerB player = AnklagerActors.Player(change.Actor);
            AnklagerAI nearest = player != null ? Nearest(player.transform.position) : null;
            if (nearest != null)
                nearest.HostPlaySound(AnklagerSound.Bless, AnklagerFavorBless.TierSoundVolume, AnklagerFavorBless.TierSoundPitch);
        }

        // The victim stands at Angry or higher in the ledger of everything or in an Anklager's own, or an Anklager
        // targets it: killing it stops a wrongdoer.
        private static bool Angered(AnklagerActor victim)
        {
            if (AnklagerSeams.Ledger.GlobalStage(victim) >= AnklagerStage.Angry || AnklagerSeams.Ledger.KnownStage(victim) >= AnklagerStage.Angry)
                return true;

            IReadOnlyList<AnklagerAI> live = AnklagerAI.Live;
            for (int i = 0; i < live.Count; i++)
            {
                if (live[i] != null && AnklagerSeams.Watcher.Target(live[i]) == victim)
                    return true;
            }

            return false;
        }

        // The host's copy of a player's health lags its own machine's: the critical flag every machine shares, and
        // the note that the player turned critical since its health was last heard, catch the copy that stayed high.
        private bool Injured(PlayerControllerB player)
        {
            return player.health < AnklagerFavorLedger.FullHealth || player.criticallyInjured || _healthUnknown.Contains(AnklagerActors.From(player));
        }

        private static AnklagerAI Nearest(Vector3 position)
        {
            AnklagerAI nearest = null;
            float best = float.MaxValue;
            IReadOnlyList<AnklagerAI> live = AnklagerAI.Live;
            for (int i = 0; i < live.Count; i++)
            {
                AnklagerAI anklager = live[i];
                if (anklager == null || !anklager.IsSpawned)
                    continue;

                float distance = (anklager.transform.position - position).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    nearest = anklager;
                }
            }

            return nearest;
        }

        private static double Now() => NetworkManager.Singleton != null ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

        private void ReadSettings()
        {
            AnklagerConfig config = Plugin.ModConfig;
            _ledger.Settings = new AnklagerFavorSettings
            {
                Enabled = config.FavorEnabled.Value,
                Threshold = config.FavorThreshold.Value,
                Deed = config.FavorDeed.Value,
                PassivePerMinute = config.FavorPassivePerMinute.Value,
                HealEnabled = config.HealEnabled.Value,
                HealAmount = config.HealAmount.Value,
                HealCooldownSeconds = config.HealCooldownSeconds.Value,
                ProtectMultiplier = config.FavorProtectMultiplier.Value,
            };
        }

        // The witness seam's perception of an actor at one place: a kill's scene, or where a player stands.
        private readonly struct SightAt : IAnklagerFavorSight
        {
            private readonly Vector3 _scene;

            internal SightAt(Vector3 scene)
            {
                _scene = scene;
            }

            public bool Perceives(AnklagerActor actor) => AnklagerSeams.Witness.IsWitnessed(actor, _scene);
        }

        // An enemy is in the round from its spawn to its despawn, alive or dead.
        private sealed class SpawnedEnemies : IAnklagerFavorRoster
        {
            public bool IsSpawned(AnklagerActor enemy) => AnklagerActors.Enemy(enemy) != null;
        }

        // Every live Anklager as a healer of one player: its distance feet to feet, and its sight of the player.
        private readonly struct HealerCandidates : IAnklagerHealerCandidates
        {
            private readonly AnklagerActor _player;
            private readonly Vector3 _feet;

            internal HealerCandidates(AnklagerActor player, Vector3 feet)
            {
                _player = player;
                _feet = feet;
            }

            public int Count => AnklagerAI.Live.Count;

            public float Distance(int index)
            {
                AnklagerAI anklager = AnklagerAI.Live[index];
                return anklager != null && anklager.IsSpawned ? Vector3.Distance(anklager.transform.position, _feet) : float.MaxValue;
            }

            public bool Sees(int index) => AnklagerSeams.Watcher.CanSeeAround(AnklagerAI.Live[index], _player);
        }
    }
}
