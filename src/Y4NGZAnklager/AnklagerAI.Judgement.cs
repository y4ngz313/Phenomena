using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    // The judgement part on the Anklager: the host's cooldowns and last blast, the reaction to a crime it saw, the
    // rebuke, the freeze and the blast, and the messages that apply them on the machine that owns the player or the
    // enemy they strike.
    public sealed partial class AnklagerAI : IAnklagerJudgementGround<Vector3>
    {
        /// <summary>The turn rate while it faces or stares at someone.</summary>
        internal const float JudgementFaceDegreesPerSecond = 160f;

        // The rebuke: the head's glow, the flash and the guilt it gives a player, and its freeze and slow.
        private const float RebukeGlow = 0.85f;
        private const float RebukeFlash = 0.4f;
        private const float RebukeGuilt = 0.7f;
        private const float RebukeGuiltSeconds = 2.5f;
        private const float RebukeFreezeSeconds = 0.6f;
        private const float RebukeSlowFactor = 0.45f;
        private const float RebukeSlowSeconds = 2.5f;
        /// <summary>A turn this large in one step faces any point at once.</summary>
        private const float FaceAtOnceDegrees = 180f;
        /// <summary>A destination that moved less than this is not sent again: vanilla samples the NavMesh for each one.</summary>
        private const float JudgementResendMetres = 0.5f;
        /// <summary>The mixer snapshot the Ghost Girl sets on her player's machine while that player looks at her.</summary>
        private const int HauntMixerSnapshot = 1;
        /// <summary>How fast a blast throws a struck player's body, in metres per second.</summary>
        private const float BodyPushSpeed = 6f;
        /// <summary>Vanilla's charred body, which the Old Bird's flame leaves with <see cref="CauseOfDeath.Burning"/>.</summary>
        private const int BurntBody = 6;
        /// <summary>The strike's damage that kills whatever the health.</summary>
        private const int KillOutright = -1;
        // What a receiving machine accepts; a number outside is taken as the nearest bound.
        private const float MaxFreezeSeconds = 5f;
        private const float MaxSlowSeconds = 10f;

        private static readonly ulong[] JudgementSingleTarget = new ulong[1];
        /// <summary>The enemies one blast hits, gathered before any is struck: a kill can change the spawned list.</summary>
        private static readonly List<JudgementEnemyHit> JudgementEnemyHits = new List<JudgementEnemyHit>();

        private AnklagerJudgementClock _judgementClock;
        private Vector3 _judgementPointSent;
        private Vector3 _judgementDestinationSent;

        /// <summary>Host: the cooldowns and the half-speed period; null on a client.</summary>
        internal AnklagerJudgementClock JudgementClock => _judgementClock;

        /// <summary>Host: the numbers of the last blast Attacking started; Recovering paces itself by them.</summary>
        internal AnklagerBlastTimes JudgementLastBlast { get; set; }

        /// <summary>Host: the time the last blast was due; Recovering ends the release clip from it.</summary>
        internal double JudgementFiredAt { get; set; }

        /// <summary>Host: the blast is off cooldown. Read every host frame.</summary>
        internal bool JudgementBlastReady => _judgementClock != null && _judgementClock.BlastReady(Time.timeAsDouble);

        /// <summary>Host: 0.5 during the half-speed period after a blast, else 1.</summary>
        internal float JudgementSpeedFactor => _judgementClock != null ? _judgementClock.SpeedFactor(Time.timeAsDouble) : 1f;

        partial void JudgementInstallBehaviours()
        {
            _judgementClock = new AnklagerJudgementClock();
            _judgementClock.StartSpawnCooldown(Time.timeAsDouble);
            SetBehaviour(AnklagerState.Witnessing, new AnklagerJudgementWitnessing(this));
            SetBehaviour(AnklagerState.Protecting, new AnklagerJudgementProtecting(this));
            SetBehaviour(AnklagerState.Judging, new AnklagerJudgementJudging(this));
            SetBehaviour(AnklagerState.Attacking, new AnklagerJudgementAttacking(this));
            SetBehaviour(AnklagerState.Recovering, new AnklagerJudgementRecovering(this));
        }

        // Every machine: a player this Anklager froze or slowed here gets its input and its speed back, and its
        // strikes stop counting (the table has entries on the host only).
        partial void JudgementShutdown()
        {
            AnklagerJudgementPlayerHold.ReleaseOwnedBy(this);
            AnklagerJudgementService.Strikes.Forget(JudgementStrikerId);
        }

        /// <summary>This Anklager's key in the strike table; valid from spawn to destruction.</summary>
        private ulong JudgementStrikerId => unchecked((ulong)GetInstanceID());

        /// <summary>Host, from the witness stream: a crime this Anklager perceived may queue a reaction.</summary>
        internal static void JudgementOnCrimePerceived(AnklagerAI anklager, AnklagerCrime crime)
        {
            try
            {
                if (anklager != null)
                    anklager.JudgementReact(crime);
            }
            catch (Exception e)
            {
                Fault("JudgementOnCrimePerceived", e);
            }
        }

        /// <summary>The numbers of a blast of this kind from the current settings.</summary>
        internal static AnklagerBlastTimes JudgementBlastTimes(AnklagerBlastKind kind)
        {
            AnklagerConfig config = Plugin.ModConfig;
            return new AnklagerBlastTimes(kind, config.JudgementChargeSeconds.Value, config.JudgementEscapeSeconds.Value,
                config.BlastCooldownSeconds.Value, config.EnragedDamageMultiplier.Value, config.JudgementDamageMultiplier.Value);
        }

        /// <summary>Host: the stalking or the hunting speed, times the speed factor and the half-speed period after a blast.</summary>
        internal float JudgementSpeed(bool hunting)
        {
            AnklagerConfig config = Plugin.ModConfig;
            return (hunting ? config.SpeedEnraged.Value : config.SpeedStalking.Value) * config.SpeedFactor.Value * JudgementSpeedFactor;
        }

        /// <summary>Host: turns the body's yaw toward <paramref name="point"/>; returns the yaw still to turn, in degrees.</summary>
        internal float JudgementTurnTowards(Vector3 point, float degreesPerSecond, float dt)
        {
            Vector3 flat = point - transform.position;
            if (flat.x * flat.x + flat.z * flat.z < 0.0001f)
                return 0f;

            Vector3 euler = transform.eulerAngles;
            float wanted = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            // Vanilla's Update sends the owner's yaw to the clients. A teleport under way places it itself.
            if (!AnklagerSeams.Watcher.IsTeleporting(this))
            {
                euler.y = Mathf.MoveTowardsAngle(euler.y, wanted, degreesPerSecond * dt);
                transform.eulerAngles = euler;
            }

            return Mathf.Abs(Mathf.DeltaAngle(euler.y, wanted));
        }

        /// <summary>
        /// Host: walks toward <paramref name="point"/> through the watcher's ship rule, stopping within the tolerance.
        /// Every move of this part starts here, so here alone it lifts the stop <see cref="HostStop"/> set. False
        /// when it stands instead: within the tolerance, during a teleport or without an agent on the NavMesh.
        /// </summary>
        internal bool JudgementMoveTowards(Vector3 point, float speed, float toleranceMetres)
        {
            if (AnklagerSeams.Watcher.IsTeleporting(this))
            {
                HostStop();
                return false;
            }

            if (!IsServer || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
                return false;

            if (!AnklagerJudgementMoves.TryDestination(this, transform.position, point, toleranceMetres, out Vector3 goal))
            {
                HostStop();
                return false;
            }

            agent.isStopped = false;
            agent.speed = speed;
            // A destination another part set since counts as a change; vanilla's DoAIInterval hands the destination to the agent.
            if (moveTowardsDestination && destination == _judgementDestinationSent
                && (goal - _judgementPointSent).sqrMagnitude <= JudgementResendMetres * JudgementResendMetres)
            {
                return true;
            }

            SetDestinationToPosition(goal);
            _judgementPointSent = goal;
            _judgementDestinationSent = destination;
            return true;
        }

        Vector3 IAnklagerJudgementGround<Vector3>.OutsideShip(Vector3 goal) => AnklagerSeams.Watcher.OutsideShip(this, goal);

        float IAnklagerJudgementGround<Vector3>.SqrDistance(Vector3 a, Vector3 b) => (a - b).sqrMagnitude;

        /// <summary>Host: rebukes the actor when the rebuke is off its cooldown; true when it did. The stalking behaviour asks through the seam.</summary>
        internal bool HostJudgementTryRebuke(AnklagerActor actor)
        {
            if (!IsServer || _judgementClock == null || !AnklagerActors.IsPresent(actor)
                || !AnklagerActors.TryGetPoints(actor, out _, out _, out Vector3 feet)
                || !_judgementClock.TryStartRebuke(Time.timeAsDouble))
            {
                return false;
            }

            AnklagerSeams.Ledger.NoteRebuke(this, actor);
            JudgementTurnTowards(feet, FaceAtOnceDegrees, 1f);
            HostPlaySound(AnklagerSound.Rebuke, 1f, 1f);
            HostBurst(AnklagerBurst.Rebuke, HeadGlow != null ? HeadGlow.position : transform.position, 1f);
            HostRaiseGlow(RebukeGlow);
            if (actor.IsPlayer)
            {
                HostFlash(AnklagerActors.Player(actor), RebukeFlash, false);
                AnklagerSeams.LocalEffects.HostSpikeGuilt(actor, RebukeGuilt, RebukeGuiltSeconds);
            }

            HostJudgementFreeze(actor, RebukeFreezeSeconds, RebukeSlowFactor, RebukeSlowSeconds);
            return true;
        }

        /// <summary>
        /// Host: a player is held still and then slowed on its own machine; an enemy is stunned on every machine,
        /// as vanilla's stun runs everywhere (a type that cannot be stunned refuses it).
        /// </summary>
        internal void HostJudgementFreeze(AnklagerActor actor, float freezeSeconds, float slowFactor, float slowSeconds)
        {
            if (!IsServer || !IsSpawned)
                return;

            if (actor.IsPlayer)
            {
                PlayerControllerB player = AnklagerActors.Player(actor);
                if (player != null && player.isPlayerControlled && !player.isPlayerDead)
                    JudgementHoldClientRpc(player.playerClientId, freezeSeconds, slowFactor, slowSeconds, VictimRpc.TargetOwner(player));
                return;
            }

            EnemyAI enemy = AnklagerActors.Enemy(actor);
            if (enemy != null && !enemy.isEnemyDead)
                JudgementStunEnemyClientRpc(enemy.NetworkObjectId, freezeSeconds);
        }

        /// <summary>Host: the judgement that froze the player stopped early, so its freeze ends now on the player's machine.</summary>
        internal void HostJudgementUnfreeze(AnklagerActor actor)
        {
            PlayerControllerB player = AnklagerActors.Player(actor);
            if (IsServer && IsSpawned && player != null && player.isPlayerControlled && !player.isPlayerDead)
                JudgementUnfreezeClientRpc(player.playerClientId, VictimRpc.TargetOwner(player));
        }

        /// <summary>
        /// Host: the blast leaves the head. Every living player in reach gets the flash; the target and whoever this
        /// Anklager knows guilty are struck when in range and not in full cover.
        /// </summary>
        internal void HostJudgementFire(AnklagerActor target, in AnklagerBlastTimes times)
        {
            Transform head = HeadGlow;
            if (!IsServer || !IsSpawned || head == null)
                return;

            Vector3 origin = head.position;
            AnklagerConfig config = Plugin.ModConfig;
            float range = config.BlastRange.Value;
            bool oneHit = config.OneHitKill.Value;
            float baseDamage = config.BlastDamage.Value;
            double now = Time.timeAsDouble;
            AnklagerJudgementStrikes strikes = AnklagerJudgementService.Strikes;
            ulong striker = JudgementStrikerId;
            HostBurst(AnklagerBurst.Blast, origin, times.BurstScale);
            HostPlaySound(AnklagerSound.Blast, 1f, times.BlastPitch);

            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            for (int i = 0; players != null && i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                AnklagerActor actor = AnklagerActors.From(player);
                if (!AnklagerActors.IsPresent(actor) || !AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out _, out _))
                    continue;

                float distance = Vector3.Distance(origin, eyes);
                if (distance > range * AnklagerJudgementRules.FlashReachShare)
                    continue;

                float exposure = AnklagerSeams.Judgement.Exposure(this, actor);
                if (exposure <= 0f)
                    continue;

                Vector3 view = player.gameplayCamera != null ? player.gameplayCamera.transform.forward : player.transform.forward;
                HostFlash(player, AnklagerJudgementRules.FlashStrength(Vector3.Dot(view, (origin - eyes).normalized), distance, range, exposure, times.FlashFactor), actor == target);
                if (!AnklagerJudgementRules.IsHit(actor == target, AnklagerSeams.Ledger.IsKnownGuilty(this, actor), distance, range, exposure))
                    continue;

                int damage = oneHit ? KillOutright : AnklagerJudgementRules.PlayerDamage(AnklagerJudgementRules.Damage(baseDamage, times.DamageMultiplier, distance, range, exposure));
                if (damage == 0)
                    continue;

                try
                {
                    // Recorded before the strike, which can run within the call for a player the host controls.
                    strikes.Record(actor, striker, now);
                    JudgementStrikePlayerClientRpc(player.playerClientId, damage, (eyes - origin).normalized * BodyPushSpeed, VictimRpc.TargetOwner(player));
                }
                catch (Exception e)
                {
                    // A failure in one player's death, run here for a player the host controls, leaves the others struck.
                    Fault("JudgementStrikePlayer", e);
                }
            }

            RoundManager roundManager = RoundManager.Instance;
            if (roundManager == null)
                return;

            try
            {
                List<EnemyAI> spawned = roundManager.SpawnedEnemies;
                for (int i = 0; i < spawned.Count; i++)
                {
                    EnemyAI enemy = spawned[i];
                    AnklagerActor actor = AnklagerActors.From(enemy);
                    // An enemy that cannot be judged (a Cadaver Growth always; one the blast cannot remove) is passed
                    // over by the blast too (docs/anklager/judgement.md, "Enemies").
                    if (actor.IsNone || enemy.isEnemyDead || !AnklagerJudgementService.CanBeJudged(enemy)
                        || (actor != target && !AnklagerSeams.Ledger.IsKnownGuilty(this, actor))
                        || !AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out Vector3 centre, out _))
                    {
                        continue;
                    }

                    float distance = Vector3.Distance(origin, eyes);
                    if (distance > range)
                        continue;

                    float exposure = AnklagerSeams.Judgement.Exposure(this, actor);
                    if (AnklagerJudgementRules.IsHit(true, true, distance, range, exposure))
                        JudgementEnemyHits.Add(new JudgementEnemyHit(enemy, actor, distance, exposure, centre));
                }

                bool remove = config.RemoveUnkillableEnemies.Value;
                for (int i = 0; i < JudgementEnemyHits.Count; i++)
                {
                    JudgementEnemyHit hit = JudgementEnemyHits[i];
                    EnemyAI enemy = hit.Enemy;
                    // An enemy struck before this one can have taken it along.
                    if (enemy == null || enemy.isEnemyDead)
                        continue;

                    try
                    {
                        switch (AnklagerJudgementRules.EnemyFate(oneHit, enemy.enemyType.canDie, enemy.enemyType.canBeDestroyed, AnklagerJudgementService.Removal(enemy), remove))
                        {
                            case AnklagerEnemyFate.Killed:
                                strikes.Record(hit.Actor, striker, now);
                                HostJudgementKillEnemy(enemy, false);
                                break;
                            case AnklagerEnemyFate.Removed:
                                strikes.Record(hit.Actor, striker, now);
                                HostJudgementKillEnemy(enemy, true);
                                HostBurst(AnklagerBurst.Death, hit.Centre, 1f);
                                break;
                            case AnklagerEnemyFate.Damaged:
                                int force = AnklagerJudgementRules.EnemyForce(AnklagerJudgementRules.Damage(baseDamage, times.DamageMultiplier, hit.Distance, range, hit.Exposure));
                                if (force <= 0)
                                    break;

                                strikes.Record(hit.Actor, striker, now);
                                // Vanilla relays a hit without a player through the server to every machine's HitEnemy.
                                enemy.HitEnemyOnLocalClient(force, (hit.Centre - origin).normalized, null, true);
                                break;
                        }
                    }
                    catch (Exception e)
                    {
                        // A modded enemy's own kill or hit code failing leaves the others struck.
                        Fault("JudgementStrikeEnemy", e);
                    }
                }
            }
            finally
            {
                JudgementEnemyHits.Clear();
            }
        }

        private void HostJudgementKillEnemy(EnemyAI enemy, bool remove)
        {
            // Vanilla's destroy path (KillEnemy with destroy) despawns only a type with canBeDestroyed. Of the others
            // only the audited types are removed (EnemyFate spares the rest), and the host despawns them itself.
            // Butler Bees hold nothing outside themselves. The Ghost Girl dims her player's sound while that player
            // looks at her, and only her own update gives it back, so that player's machine takes it back first: the
            // message travels on the same reliable channel as the despawn and arrives before it (it runs within the
            // call for the host's own player).
            if (remove && !enemy.enemyType.canBeDestroyed)
            {
                if (AnklagerJudgementService.Removal(enemy) != AnklagerEnemyRemoval.Audited)
                    return;
                if (enemy is DressGirlAI girl && girl.hauntingPlayer != null)
                    JudgementEndHauntClientRpc(girl.hauntingPlayer.playerClientId, enemy.NetworkObjectId, VictimRpc.TargetOwner(girl.hauntingPlayer));
                if (enemy.NetworkObject != null && enemy.NetworkObject.IsSpawned)
                    enemy.NetworkObject.Despawn(true);
                return;
            }

            if (enemy.IsOwner)
            {
                enemy.KillEnemyOnOwnerClient(remove);
                return;
            }

            JudgementSingleTarget[0] = enemy.OwnerClientId;
            JudgementKillEnemyClientRpc(enemy.NetworkObjectId, remove, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = JudgementSingleTarget } });
        }

        private void JudgementReact(in AnklagerCrime crime)
        {
            if (!IsServer || _brain == null || _judgementClock == null || crime.Offender.IsNone)
                return;

            double now = Time.timeAsDouble;
            switch (AnklagerJudgementRules.ChooseReaction(crime.Kind, crime.Perception == AnklagerPerception.Seen, crime.Repeat, crime.VictimFavored,
                AnklagerJudgementRules.IsBusy(_brain.State), _brain.HasQueuedWitness, _judgementClock.ProtectReady(crime.Offender, now),
                AnklagerSeams.Ledger.Stage(this, crime.Offender), AnklagerActors.IsPresent(crime.Victim)))
            {
                case AnklagerReactionChoice.GraveWitness:
                    _brain.QueueWitness(new AnklagerReaction(crime.Offender, crime.Victim, true));
                    break;
                case AnklagerReactionChoice.Protect:
                    _brain.QueueProtect(new AnklagerReaction(crime.Offender, crime.Victim, false));
                    _judgementClock.StartProtectCooldown(crime.Offender, now);
                    break;
                case AnklagerReactionChoice.LightNotice:
                    _brain.QueueWitness(new AnklagerReaction(crime.Offender, crime.Victim, false));
                    break;
            }
        }

        /// <summary>The spawned enemy with this id that is neither an Anklager nor dead, on this machine; else null.</summary>
        private static EnemyAI JudgementLivingEnemy(ulong enemyId)
        {
            EnemyAI enemy = AnklagerActors.Enemy(AnklagerActor.Enemy(enemyId));
            return enemy == null || enemy is AnklagerAI || enemy.isEnemyDead ? null : enemy;
        }

        [ClientRpc]
        private void JudgementHoldClientRpc(ulong slot, float freezeSeconds, float slowFactor, float slowSeconds, ClientRpcParams rpcParams = default)
        {
            PlayerControllerB player = VictimRpc.LocalVictimFromSlot(slot);
            if (player == null || player.isPlayerDead || _shutDown)
                return;

            AnklagerJudgementPlayerHold.Apply(this, player, AnklagerSnapshot.Sane(freezeSeconds, 0f, MaxFreezeSeconds),
                AnklagerSnapshot.Sane(slowFactor, 0f, 1f), AnklagerSnapshot.Sane(slowSeconds, 0f, MaxSlowSeconds));
        }

        [ClientRpc]
        private void JudgementUnfreezeClientRpc(ulong slot, ClientRpcParams rpcParams = default)
        {
            PlayerControllerB player = VictimRpc.LocalVictimFromSlot(slot);
            if (player != null)
                AnklagerJudgementPlayerHold.Unfreeze(this, player);
        }

        [ClientRpc]
        private void JudgementStrikePlayerClientRpc(ulong slot, int damage, Vector3 push, ClientRpcParams rpcParams = default)
        {
            PlayerControllerB player = VictimRpc.LocalVictimFromSlot(slot);
            if (player == null || player.isPlayerDead || !player.isPlayerControlled)
                return;

            // Vanilla's kill and damage run only on the owner and send their own messages, so every machine agrees
            // on the death. Before a kill the input and speed come back; a hit that only hurts leaves any freeze or
            // slow running, and the hold ends by itself if the hit kills.
            push = Vector3.ClampMagnitude(push, BodyPushSpeed);
            if (damage < 0)
            {
                AnklagerJudgementPlayerHold.Release(player);
                player.KillPlayer(push, spawnBody: true, causeOfDeath: CauseOfDeath.Burning, deathAnimation: BurntBody);
            }
            else if (damage > 0)
            {
                player.DamagePlayer(damage, hasDamageSFX: true, callRPC: true, causeOfDeath: CauseOfDeath.Burning, deathAnimation: BurntBody, fallDamage: false, force: push);
            }
        }

        [ClientRpc]
        private void JudgementKillEnemyClientRpc(ulong enemyId, bool remove, ClientRpcParams rpcParams = default)
        {
            EnemyAI enemy = JudgementLivingEnemy(enemyId);
            if (enemy == null)
                return;

            try
            {
                // The owner kills it; ownership that moved while the message travelled takes vanilla's server path, which needs none.
                if (enemy.IsOwner)
                    enemy.KillEnemyOnOwnerClient(remove);
                else
                    enemy.KillEnemyServerRpc(remove || (enemy.enemyType != null && enemy.enemyType.destroyOnDeath));
            }
            catch (Exception e)
            {
                Fault("JudgementKillEnemy", e);
            }
        }

        /// <summary>
        /// The haunted player's machine, just before a removed Ghost Girl despawns: she stops, so she cannot dim the
        /// sound again before the despawn arrives, and the sound she dimmed comes back the way her own update brings
        /// it back. Another mixer snapshot (the ship leaving, a death) is left alone.
        /// </summary>
        [ClientRpc]
        private void JudgementEndHauntClientRpc(ulong slot, ulong girlId, ClientRpcParams rpcParams = default)
        {
            if (VictimRpc.LocalVictimFromSlot(slot) == null)
                return;

            try
            {
                if (AnklagerActors.Enemy(AnklagerActor.Enemy(girlId)) is DressGirlAI girl)
                    girl.enabled = false;

                SoundManager sound = SoundManager.Instance;
                if (sound != null && sound.currentMixerSnapshotID == HauntMixerSnapshot)
                    sound.SetDiageticMixerSnapshot();
            }
            catch (Exception e)
            {
                Fault("JudgementEndHaunt", e);
            }
        }

        [ClientRpc]
        private void JudgementStunEnemyClientRpc(ulong enemyId, float seconds)
        {
            EnemyAI enemy = JudgementLivingEnemy(enemyId);
            if (enemy == null)
                return;

            try { enemy.SetEnemyStunned(true, AnklagerSnapshot.Sane(seconds, 0f, MaxFreezeSeconds)); }
            catch (Exception e) { Fault("JudgementStunEnemy", e); }
        }

        private readonly struct JudgementEnemyHit
        {
            internal readonly EnemyAI Enemy;
            internal readonly AnklagerActor Actor;
            internal readonly float Distance;
            internal readonly float Exposure;
            internal readonly Vector3 Centre;

            internal JudgementEnemyHit(EnemyAI enemy, AnklagerActor actor, float distance, float exposure, Vector3 centre)
            {
                Enemy = enemy;
                Actor = actor;
                Distance = distance;
                Exposure = exposure;
                Centre = centre;
            }
        }
    }
}
