using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    // Procedural needle-impale melee attacks (LocustState.Catch = 4).
    // No living player input lock or forced camera turn: the server initiates one of the 4 authored
    // clips (3 standing variants or low-ceiling CrouchStab), tracks facing through wind-up, locks
    // facing during the active strike window, tests the live animated Needle.R/Needle.L blade segment
    // against alive targetable players (including Debug Tools dummies), sends an instant intact-ragdoll
    // Stabbing kill on first contact, pins the corpse torso (bodyParts[5]) to ImpaleSocket/ImpaleSocket.L
    // on every peer, and flings the corpse ballistically at ReleaseSeconds with wall/floor BloodFX splatter
    // and host-authoritative post-death corpse impact detonation.
    public sealed partial class LocustAI
    {
        private const int BladeSweepSubsteps = 3;
        private const float EntryBloodSplatterScale = 0.65f;
        private const float VictimDeathCameraInitialSeconds = 2.2f;

        // Server only.
        private readonly HuntAttackStateMachine _huntAttack = new HuntAttackStateMachine();
        private readonly System.Random _huntAttackRng = new System.Random();
        private float _huntContactTime;
        private bool _huntHasPrevBladePose;
        private Vector3 _huntPrevBladeBase;
        private Vector3 _huntPrevBladeTip;

        // Every machine.
        private LocustRagdollImpale _huntImpale;
        private bool _huntHasHandledKillRpc;
        private byte _huntHandledKillAttackSeq;
        private byte _huntHandledKillImpaleSeq;

        // Server, in Roam or Chase while not stunned: starts a procedural needle strike when an alive,
        // targetable player enters initiation range with clear solid-wall line of sight.
        private bool HuntServerTryBeginAttack(LocustState state)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || _huntAttack.Active || Time.time < _huntAttack.NextAllowedAttackTime)
                return false;

            PlayerControllerB[] players = round.allPlayerScripts;
            if (players == null || players.Length == 0)
                return false;

            bool crouched = _huntPosture.Crouched;
            Vector3 origin = transform.position;
            Vector3 bodyCentre = origin + Vector3.up * (_huntBody.CrouchHeight * 0.5f);
            int wallMask = round.collidersAndRoomMask;
            int preferredSlot = _huntBrain.TargetSlot;
            int bestSlot = -1;
            float bestDistSq = float.PositiveInfinity;

            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB candidate = players[i];
                if (candidate == null)
                    continue;

                bool alive = candidate.isPlayerControlled && !candidate.isPlayerDead;
                bool targetable = alive && PlayerIsTargetable(candidate);
                if (!targetable)
                    continue;

                Vector3 offset = candidate.transform.position - origin;
                float vertical = Mathf.Abs(offset.y);
                float horizSq = offset.x * offset.x + offset.z * offset.z;
                float horiz = Mathf.Sqrt(horizSq);
                if (!_huntAttack.CanInitiate(state, false, Time.time, crouched, alive, targetable, horiz, vertical, in _huntBody))
                    continue;

                Vector3 chest = candidate.upperSpine != null
                    ? candidate.upperSpine.position
                    : (candidate.gameplayCamera != null ? candidate.gameplayCamera.transform.position : candidate.transform.position + Vector3.up * 1.3f);
                if (Physics.Linecast(bodyCentre, chest, wallMask, QueryTriggerInteraction.Ignore))
                    continue;

                if (i == preferredSlot)
                {
                    bestSlot = i;
                    break;
                }

                if (horizSq < bestDistSq)
                {
                    bestDistSq = horizSq;
                    bestSlot = i;
                }
            }

            if (bestSlot < 0)
                return false;

            HuntAttackSpec spec = _huntAttack.Begin(crouched, bestSlot, _huntAttackRng.Next);
            _huntHasPrevBladePose = false;
            EnsureHuntImpale().ResetSocketVelocitySample();

            HuntServerStopMoving();
            this.HoldAgent();
            _huntMoving = false;

            _huntServerSnapshot.State = (byte)LocustState.Catch;
            _huntServerSnapshot.Crouched = crouched;
            _huntServerSnapshot.Moving = false;
            _huntServerSnapshot.VictimSlot = (short)bestSlot;
            _huntServerSnapshot.AttackKind = (byte)spec.Kind;
            _huntServerSnapshot.CatchSeq++;
            _huntServerSnapshot.ImpaledSlot = -1;
            _huntServerSnapshot.ImpaleState = (byte)HuntImpaleState.None;

            SwitchToBehaviourState((int)LocustState.Catch);
            HuntPublish();
            Plugin.Log.LogInfo($"[Locust] attack {spec.StateName} started (crouched={crouched}, aim slot {bestSlot})");
            return true;
        }

        // Server, every Update while in Catch: tracks facing during wind-up, locks facing once active,
        // flings pinned corpse at ReleaseSeconds, finishes cleanly at ClipSeconds, and drops gently on stun/abort.
        private void HuntServerCatchTick(bool stunned)
        {
            this.HoldAgent();
            if (!_huntAttack.Active)
            {
                if (currentBehaviourStateIndex == (int)LocustState.Catch)
                {
                    SwitchToBehaviourState((int)LocustState.Roam);
                    _huntServerSnapshot.State = (byte)LocustState.Roam;
                    HuntPublish();
                }
                return;
            }

            PlayerControllerB aimTarget = VictimRpc.FromSlot(_huntAttack.AimSlot);
            bool aimLostInWindup = _huntAttack.Phase == HuntAttackPhase.Windup
                && (aimTarget == null || !aimTarget.isPlayerControlled || aimTarget.isPlayerDead || !PlayerIsTargetable(aimTarget));

            bool impaledBodyLost = _huntAttack.HasPinnedVictim
                && EnsureHuntImpale().IsPinnedBodyLostOnServer(_huntAttack.ImpaledSlot, Time.time - _huntContactTime);

            int impaledBeforeStep = _huntAttack.ImpaledSlot;
            HuntAttackSpec specBeforeStep = _huntAttack.Attack;
            HuntAttackEvent evt = _huntAttack.Step(Time.deltaTime, Time.time, stunned, aimLostInWindup, impaledBodyLost);

            switch (evt)
            {
                case HuntAttackEvent.ReleaseFling:
                    HuntServerReleaseFling(impaledBeforeStep, in specBeforeStep);
                    return;

                case HuntAttackEvent.FinishKill:
                    HuntFinishAttack("finished (kill)", preferChase: false);
                    return;

                case HuntAttackEvent.FinishWhiff:
                    HuntFinishAttack("finished (whiff)", preferChase: true);
                    return;

                case HuntAttackEvent.AbortDrop:
                    HuntAbortAttack(
                        stunned ? "aborted (stunned during lift), corpse dropped" : "aborted (corpse lost), dropped",
                        switchToRoam: true);
                    return;

                case HuntAttackEvent.AbortClean:
                    HuntAbortAttack(
                        stunned ? "aborted (stunned)" : "aborted (target lost in windup)",
                        switchToRoam: true);
                    return;
            }

            if (_huntAttack.IsTrackingFacing && aimTarget != null)
                HuntTurnToward(aimTarget.transform.position);
        }

        // Server, post-Animator in LateUpdate during [ActiveHitStartSeconds .. ActiveHitEndSeconds]:
        // sub-steps the live striking needle segment across the frame and impales the first valid player hit.
        private void HuntServerTestBladeHit()
        {
            if (this.IsStunned() || !_huntAttack.IsHitWindowOpen)
            {
                _huntHasPrevBladePose = false;
                return;
            }

            StartOfRound round = StartOfRound.Instance;
            if (round == null || round.allPlayerScripts == null)
                return;

            LocustRagdollImpale impale = EnsureHuntImpale();
            HuntAttackSpec spec = _huntAttack.Attack;
            if (!impale.TryGetBladeSegment(in spec, out Vector3 currBase, out Vector3 currTip))
                return;

            Vector3 prevBase = _huntHasPrevBladePose ? _huntPrevBladeBase : currBase;
            Vector3 prevTip = _huntHasPrevBladePose ? _huntPrevBladeTip : currTip;
            int substeps = _huntHasPrevBladePose ? BladeSweepSubsteps : 1;

            _huntPrevBladeBase = currBase;
            _huntPrevBladeTip = currTip;
            _huntHasPrevBladePose = true;

            Vector3 locustOrigin = transform.position;
            Vector3 locustForward = transform.forward;
            Vector3 locustChest = locustOrigin + Vector3.up * (_huntBody.CrouchHeight * 0.65f);
            int wallMask = round.collidersAndRoomMask;

            var hOrigin = new HuntVec3(locustOrigin.x, locustOrigin.y, locustOrigin.z);
            var hForward = new HuntVec3(locustForward.x, locustForward.y, locustForward.z);

            int hitSlot = -1;
            PlayerControllerB hitPlayer = null;
            float bestDistSq = float.PositiveInfinity;

            PlayerControllerB[] players = round.allPlayerScripts;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB candidate = players[i];
                if (candidate == null || !candidate.isPlayerControlled || candidate.isPlayerDead
                    || !PlayerIsTargetable(candidate))
                {
                    continue;
                }

                Vector3 pos = candidate.transform.position;
                float topOffset = candidate.gameplayCamera != null
                    ? Mathf.Clamp(
                        candidate.gameplayCamera.transform.position.y - pos.y,
                        HuntImpalePhysics.PlayerCapsuleMinTopOffset,
                        HuntImpalePhysics.PlayerCapsuleMaxTopOffset)
                    : HuntImpalePhysics.PlayerCapsuleDefaultTopOffset;
                var capBottom = new HuntVec3(pos.x, pos.y + HuntImpalePhysics.PlayerCapsuleBottomOffset, pos.z);
                var capTop = new HuntVec3(pos.x, pos.y + topOffset, pos.z);

                for (int step = 1; step <= substeps; step++)
                {
                    float t = step / (float)substeps;
                    Vector3 stepBase = Vector3.Lerp(prevBase, currBase, t);
                    Vector3 stepTip = Vector3.Lerp(prevTip, currTip, t);

                    if (!HuntImpalePhysics.TestBladeHit(
                            hOrigin,
                            hForward,
                            new HuntVec3(stepBase.x, stepBase.y, stepBase.z),
                            new HuntVec3(stepTip.x, stepTip.y, stepTip.z),
                            HuntImpalePhysics.BladeCapsuleRadius,
                            capBottom,
                            capTop,
                            HuntImpalePhysics.PlayerCapsuleRadius,
                            out HuntVec3 contact,
                            out float distSq))
                    {
                        continue;
                    }

                    if (distSq >= bestDistSq)
                        continue;

                    var contactVec = new Vector3(contact.X, contact.Y, contact.Z);
                    if (Physics.Linecast(locustChest, contactVec, wallMask, QueryTriggerInteraction.Ignore)
                        || Physics.Linecast(stepBase, contactVec, wallMask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }

                    bestDistSq = distSq;
                    hitSlot = i;
                    hitPlayer = candidate;
                    break;
                }
            }

            if (hitSlot < 0 || hitPlayer == null || !_huntAttack.TryRegisterContact(hitSlot))
                return;

            _huntContactTime = Time.time;
            _huntHasPrevBladePose = false;

            _huntServerSnapshot.ImpaledSlot = (short)hitSlot;
            _huntServerSnapshot.ImpaleSeq++;
            _huntServerSnapshot.ImpaleState = (byte)HuntImpaleState.Pinned;
            HuntPublish();
            HuntApplyLatest();

            HuntImpaleKillClientRpc(
                (ulong)hitSlot,
                _huntServerSnapshot.CatchSeq,
                _huntServerSnapshot.ImpaleSeq,
                VictimRpc.TargetOwner(hitPlayer));

            Plugin.Log.LogInfo(
                $"[Locust] {spec.StateName} impaled slot {hitSlot} at t={_huntAttack.Elapsed:F3}s");
        }

        // Server, at ReleaseSeconds: computes authoritative fling velocity from live socket velocity blended
        // with the authored release tangent * speed, updates snapshot, and broadcasts the fling RPC.
        private void HuntServerReleaseFling(int victimSlot, in HuntAttackSpec spec)
        {
            LocustRagdollImpale impale = EnsureHuntImpale();
            Vector3 worldTangent = transform.TransformDirection(
                new Vector3(spec.ReleaseTangentLocalX, spec.ReleaseTangentLocalY, spec.ReleaseTangentLocalZ));
            Vector3 measured = impale.SocketVelocity;
            bool hasMeasured = impale.HasSocketVelocity;

            HuntVec3 fling = HuntImpalePhysics.ComputeReleaseVelocity(
                new HuntVec3(worldTangent.x, worldTangent.y, worldTangent.z),
                spec.ReleaseSpeedMps,
                new HuntVec3(measured.x, measured.y, measured.z),
                hasMeasured,
                isGentleDrop: false);

            Transform socket = impale.GetSocket(in spec);
            Vector3 releasePos = socket != null ? socket.position : transform.position + Vector3.up * 1.5f;
            var flingVel = new Vector3(fling.X, fling.Y, fling.Z);

            _huntServerSnapshot.ImpaledSlot = -1;
            _huntServerSnapshot.ImpaleState = (byte)HuntImpaleState.Flung;
            HuntPublish();

            if (victimSlot >= 0)
            {
                HuntRagdollFlingClientRpc(
                    (short)victimSlot,
                    _huntServerSnapshot.CatchSeq,
                    _huntServerSnapshot.ImpaleSeq,
                    releasePos,
                    flingVel);
                Plugin.Log.LogInfo(
                    $"[Locust] {spec.StateName} flung slot {victimSlot} at {flingVel.magnitude:F1} m/s");
            }
        }

        private void HuntFinishAttack(string outcome, bool preferChase)
        {
            _huntHasPrevBladePose = false;
            _huntServerSnapshot.VictimSlot = -1;
            _huntServerSnapshot.AttackKind = (byte)HuntAttackKind.None;
            _huntServerSnapshot.ImpaledSlot = -1;
            _huntServerSnapshot.ImpaleState = (byte)HuntImpaleState.None;
            Plugin.Log.LogInfo($"[Locust] attack {outcome}");

            if (currentBehaviourStateIndex == (int)LocustState.Catch)
            {
                LocustState next = LocustState.Roam;
                if (preferChase)
                {
                    PlayerControllerB chased = VictimRpc.FromSlot(_huntBrain.TargetSlot);
                    if (chased != null && chased.isPlayerControlled && !chased.isPlayerDead && PlayerIsTargetable(chased))
                        next = LocustState.Chase;
                }

                SwitchToBehaviourState((int)next);
                _huntServerSnapshot.State = (byte)next;
            }
            HuntPublish();
        }

        private void HuntAbortAttack(string outcome, bool switchToRoam)
        {
            HuntAttackEvent evt = _huntAttack.ForceAbort(Time.time);
            _huntHasPrevBladePose = false;
            bool hadPinned = evt == HuntAttackEvent.AbortDrop
                || _huntServerSnapshot.ImpaleState == (byte)HuntImpaleState.Pinned;

            _huntServerSnapshot.VictimSlot = -1;
            _huntServerSnapshot.AttackKind = (byte)HuntAttackKind.None;
            _huntServerSnapshot.ImpaledSlot = -1;
            _huntServerSnapshot.ImpaleState = hadPinned
                ? (byte)HuntImpaleState.Dropped
                : (byte)HuntImpaleState.None;

            if (hadPinned)
                _huntImpale?.ReleaseGentleDrop();

            Plugin.Log.LogInfo($"[Locust] attack {outcome}");

            if (switchToRoam && IsSpawned && currentBehaviourStateIndex == (int)LocustState.Catch)
            {
                SwitchToBehaviourState((int)LocustState.Roam);
                _huntServerSnapshot.State = (byte)LocustState.Roam;
            }
            if (IsSpawned)
                HuntPublish();
        }

        private void HuntTurnToward(Vector3 point)
        {
            Vector3 toPoint = point - transform.position;
            if (toPoint.x * toPoint.x + toPoint.z * toPoint.z < 0.0001f)
                return;

            Vector3 euler = transform.eulerAngles;
            float yaw = Mathf.MoveTowardsAngle(euler.y, Mathf.Atan2(toPoint.x, toPoint.z) * Mathf.Rad2Deg, AgentAngularSpeed * Time.deltaTime);
            transform.eulerAngles = new Vector3(euler.x, yaw, euler.z);
        }

        [ClientRpc]
        private void HuntImpaleKillClientRpc(
            ulong slot,
            byte attackSeq,
            byte impaleSeq,
            ClientRpcParams clientRpcParams = default)
        {
            if (!IsSpawned)
                return;
            if (_huntHasHandledKillRpc && _huntHandledKillAttackSeq == attackSeq && _huntHandledKillImpaleSeq == impaleSeq)
                return;

            // Messages arrive before Update; ensure impale controller and apply latest snapshot so pinning begins immediately.
            LocustRagdollImpale impale = EnsureHuntImpale();
            HuntApplyLatest();

            PlayerControllerB victim = VictimRpc.LocalVictimFromSlot(slot);
            if (victim == null || victim.isPlayerDead || !victim.isPlayerControlled)
                return;

            if ((victim.transform.position - transform.position).sqrMagnitude > LocustRagdollImpale.MaxVictimVerifyDistanceSq)
            {
                Plugin.Log.LogInfo($"[Locust] impale kill skipped slot {slot}: player too far (teleported)");
                return;
            }

            _huntHasHandledKillRpc = true;
            _huntHandledKillAttackSeq = attackSeq;
            _huntHandledKillImpaleSeq = impaleSeq;

            // Instant intact ragdoll kill: CauseOfDeath.Stabbing + Vector3.zero + deathAnimation 0
            // never triggers Y4NGZBloodFX pre-death gibs, keeping the corpse intact for needle lift & throw.
            victim.KillPlayer(Vector3.zero, spawnBody: true, CauseOfDeath.Stabbing, deathAnimation: 0);

            // Preserve vanilla 1st-person death camera tracking deadBody.bodyParts[0] across the lift and throw
            // (local player only; never touch for Debug Tools host dummies).
            GameNetworkManager game = GameNetworkManager.Instance;
            if (game != null && victim == game.localPlayerController && victim.isPlayerDead)
                victim.isInGameOverAnimation = Mathf.Max(victim.isInGameOverAnimation, VictimDeathCameraInitialSeconds);

            // Attach freshly spawned DeadBodyInfo on frame 0 if pin is already armed.
            impale.TickUpdate(0f, Time.time, IsServer);
            Plugin.Log.LogInfo($"[Locust] impale killed slot {slot} (seq {attackSeq}/{impaleSeq})");
        }

        [ClientRpc]
        private void HuntRagdollFlingClientRpc(
            short slot,
            byte attackSeq,
            byte impaleSeq,
            Vector3 releasePos,
            Vector3 flingVelocity)
        {
            if (!IsSpawned || slot < 0)
                return;

            LocustRagdollImpale impale = EnsureHuntImpale();
            HuntApplyLatest();
            impale.ApplyFling(slot, attackSeq, impaleSeq, releasePos, flingVelocity, Time.time, IsServer);
        }

        // Every machine, when HuntApply sees an impale state change inside Catch.
        private void HuntPresentImpale(in HuntSnapshot snapshot, in HuntSnapshot previous, bool first)
        {
            LocustRagdollImpale impale = EnsureHuntImpale();
            if (snapshot.ImpaleState == (byte)HuntImpaleState.Pinned && snapshot.ImpaledSlot >= 0)
            {
                bool isNewImpale = first
                    || snapshot.ImpaleSeq != previous.ImpaleSeq
                    || snapshot.CatchSeq != previous.CatchSeq
                    || previous.ImpaleState != (byte)HuntImpaleState.Pinned;
                if (!isNewImpale)
                    return;

                HuntAttackSpec spec = HuntAttackCatalog.GetOrFallback((HuntAttackKind)snapshot.AttackKind, snapshot.Crouched);
                if (!first)
                {
                    CreatureAudioSetup.TransmitOneShot(creatureSFX, HuntAudio.Kill);
                    HuntPlayEntrySplatter(in spec, snapshot.ImpaledSlot);
                }

                impale.BeginPin(snapshot.ImpaledSlot, in spec, snapshot.CatchSeq, snapshot.ImpaleSeq, Time.time, IsServer);
                return;
            }

            if (snapshot.ImpaleState == (byte)HuntImpaleState.Flung)
            {
                // On fast ImpaleSweep contacts (50 ms before release), NetworkVariable replication can
                // coalesce Pinned directly into Flung; still play the kill cue and entry splatter once.
                if (!first && snapshot.ImpaleSeq != previous.ImpaleSeq && previous.ImpaleState != (byte)HuntImpaleState.Pinned)
                {
                    HuntAttackSpec spec = HuntAttackCatalog.GetOrFallback((HuntAttackKind)snapshot.AttackKind, snapshot.Crouched);
                    CreatureAudioSetup.TransmitOneShot(creatureSFX, HuntAudio.Kill);
                    HuntPlayEntrySplatter(in spec, snapshot.ImpaledSlot >= 0 ? snapshot.ImpaledSlot : snapshot.VictimSlot);
                }

                impale.MarkAwaitingFlingRpc(snapshot.CatchSeq, snapshot.ImpaleSeq, Time.time);
                return;
            }

            if (impale.IsPinnedOrPending)
                impale.ReleaseGentleDrop();
        }

        private void HuntPlayEntrySplatter(in HuntAttackSpec spec, int slot)
        {
            Transform socket = EnsureHuntImpale().GetSocket(in spec);
            Vector3 point = socket != null ? socket.position : transform.position + Vector3.up * 1.4f;
            Vector3 outward = socket != null ? socket.forward : -transform.forward;
            if (outward.sqrMagnitude < 1e-4f)
                outward = Vector3.up;
            else
                outward.Normalize();

            int key = GetInstanceID() ^ ((slot + 1) * 397);
            LocustBloodFxBridge.PlayImpactSplatter(key, point, outward, -outward * 6f, EntryBloodSplatterScale);
        }

        private void HuntOnRoundReset(bool canBroadcast)
        {
            if (canBroadcast && IsServer && IsSpawned && _huntAttack.Active)
                HuntAbortAttack("aborted (round reset)", switchToRoam: true);
            _huntAttack.Reset();
            _huntHasPrevBladePose = false;
            _huntHasHandledKillRpc = false;
            _huntImpale?.OnRoundReset();
        }

        // Despawn or destroy: nothing of an attack or pinned/flung corpse outlives the creature.
        private void HuntDropCatch()
        {
            _huntAttack.Reset();
            _huntHasPrevBladePose = false;
            _huntHasHandledKillRpc = false;
            _huntImpale?.DropAll(dropBones: true);
        }

        partial void HuntLateUpdate()
        {
            if (!IsSpawned)
                return;

            LocustRagdollImpale impale = EnsureHuntImpale();
            impale.TickLateUpdate(IsServer);

            if ((LocustState)_huntApplied.State == LocustState.Catch)
            {
                HuntAttackSpec spec = HuntAttackCatalog.GetOrFallback((HuntAttackKind)_huntApplied.AttackKind, _huntApplied.Crouched);
                impale.SampleSocketVelocity(in spec, Time.deltaTime);
            }

            if (IsServer && _huntServerState == LocustState.Catch && _huntAttack.Active)
            {
                if (!this.IsStunned() && _huntAttack.IsHitWindowOpen)
                    HuntServerTestBladeHit();
                else
                    _huntHasPrevBladePose = false;
            }
        }
    }
}
