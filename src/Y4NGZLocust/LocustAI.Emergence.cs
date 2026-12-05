using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZLocust.Broadcast;
using Y4NGZLocust.Emergence;

namespace Y4NGZLocust
{
    // The crawl-out. The server warps the agent to where the clip leaves the body, keeps it stopped and publishes the
    // clip's start in one NetworkVariable. Every machine, late joiners included, plays TvExit on a local clock rebuilt
    // from the server time: it shows the body renderer alone, reveals the bone groups by swapping zero-scale stand-ins
    // into the skinned mesh's bones array, and pins the model to the pose the clip climbs out of, lowered by the drop
    // during the descent. At the clip's end the server shows the Locust and starts the hunt. There is no change
    // callback: each machine acts from the current value in Update, so the order in which the broadcast, emergence and
    // hunt values arrive does not matter.
    public sealed partial class LocustAI
    {
        private const string EmergenceVisualPath = "VisualRoot";

        private static readonly int TvExitHash = Animator.StringToHash("TvExit");

        private readonly NetworkVariable<EmergenceSnapshot> _emergence = new NetworkVariable<EmergenceSnapshot>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _warnedClientEmergence;

        // Server only: where the clip leaves the body, and how the start placed the agent there.
        private Vector3 _emergenceStandPoint;
        private StandResult _emergenceStand;

        // The rig, bound once per creature on the first frame of the clip.
        private bool _emergenceBound;
        private Transform _emergenceVisual;
        private SkinnedMeshRenderer _emergenceBody;
        private Transform[] _emergenceBones;
        private int[] _emergenceGroup;

        // While the clip plays: one zero-scale stand-in per bone and the array handed to the renderer.
        private Transform[] _emergenceStandIns;
        private Transform[] _emergenceWorking;
        private Vector3 _emergenceVisualLocalPosition;
        private Quaternion _emergenceVisualLocalRotation;
        private Vector3 _emergencePinStart;
        private Vector3 _emergencePinPosition;
        private Quaternion _emergencePinRotation;
        private bool _emergencePresenting;
        private float _emergenceClock;
        private int _emergenceSteps;
        private int _emergenceShown;

        // A client's emergence sound: whether its source is held, the source's own local position and the world point it is held at.
        private bool _emergenceSoundHeld;
        private Vector3 _emergenceSoundLocalPosition;
        private Vector3 _emergenceSoundPoint;

        /// <summary>
        /// Plays the crawl-out from a root pose and, at its end, shows the Locust and starts the hunt. Server only.
        /// position and yaw are the root pose the TvExit clip climbs out of (for a TV, the TV's root); drop is the world
        /// vector the pinned model is lowered by during the descent (zero for a TV), and the stand point comes from the end
        /// root position + drop. With requireStand, a stand point the agent cannot be warped onto (agent disabled, no NavMesh
        /// for its type within reach, or the warp failed) refuses the start; without it the clip still plays and the Locust
        /// stands shown and inert at the end. Reads nothing of the broadcast. False, with a log line and nothing changed, when
        /// it already began, the Locust hunts, it is not spawned or dead, or requireStand refuses.
        /// </summary>
        internal bool BeginEmergence(Vector3 position, float yaw, Vector3 drop, bool requireStand)
        {
            if (!IsServer)
            {
                if (!_warnedClientEmergence)
                {
                    _warnedClientEmergence = true;
                    Plugin.Log.LogWarning("Locust: BeginEmergence is server only; ignored on this client.");
                }

                return false;
            }

            string refusal = EmergenceRules.BeginRefusal(_emergence.Value.CurrentStage, IsSpawned, isEnemyDead,
                LocustStates.IsHunt((LocustState)currentBehaviourStateIndex));
            if (refusal != null)
            {
                Plugin.Log.LogWarning("Locust emergence refused: " + refusal);
                return false;
            }

            Vector3 stand = EmergenceStandPoint(position, yaw, drop);
            NavMeshHit hit = default;
            bool sampled = agent != null && agent.enabled
                && SampleEmergenceStand(stand, out hit)
                && agent.Warp(hit.position);
            float distance = sampled ? Vector3.Distance(hit.position, stand) : float.PositiveInfinity;
            StandResult result = EmergenceRules.Stand(sampled, distance);
            if (requireStand && result == StandResult.NoNavMesh)
            {
                Plugin.Log.LogWarning($"Locust emergence refused: the agent cannot be placed within {EmergenceRules.StandSearchMeters} m of stand point {stand}");
                return false;
            }

            _emergenceStandPoint = stand;
            _emergenceStand = result;
            // Held until the hunt; setting isStopped off the NavMesh logs an error.
            if (agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = true;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            // Sends the new position now (EnemyAI.cs:596-605); vanilla Update sends the yaw (:1800-1810).
            SyncPositionToClients();

            _emergence.Value = new EmergenceSnapshot
            {
                Stage = (byte)EmergenceStage.Climbing,
                Start = BroadcastNow,
                Position = position,
                Yaw = yaw,
                Drop = drop,
            };

            Plugin.Log.LogInfo($"Locust emergence: start at {position} yaw {yaw:0.#}" + (drop != Vector3.zero ? $" drop {drop}" : string.Empty)
                + $"; stand point {stand}: {result}"
                + (sampled ? $" {distance:0.00} m" : string.Empty));
            if (result == StandResult.Snapped)
                Plugin.Log.LogWarning($"Locust emergence: NavMesh {distance:0.00} m from stand point {stand}; the body steps that far at the end");
            else if (result == StandResult.NoNavMesh)
                Plugin.Log.LogWarning($"Locust emergence: no NavMesh within {EmergenceRules.StandSearchMeters} m of stand point {stand}; the Locust will stand shown and inert");
            return true;
        }

        // Where a point at localOffset under the root sits once the root stands where the clip ends, for the root pose the clip
        // climbs out of and the drop; the default zero offset is the stand point.
        private static Vector3 EmergenceStandPoint(Vector3 position, float yaw, Vector3 drop, Vector3 localOffset = default)
        {
            EmergenceTimeline.PointAtStand(position.x, position.y, position.z, drop.x, drop.y, drop.z, yaw,
                localOffset.x, localOffset.y, localOffset.z, out float x, out float y, out float z);
            return new Vector3(x, y, z);
        }

        // The NavMesh within StandSearchMeters of a stand point. The agent type matters: the warp needs a surface baked for it.
        private bool SampleEmergenceStand(Vector3 stand, out NavMeshHit hit)
        {
            hit = default;
            return agent != null && NavMesh.SamplePosition(stand, out hit, EmergenceRules.StandSearchMeters,
                new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask });
        }

        partial void EmergenceUpdate()
        {
            if (!IsSpawned)
                return;

            EmergenceSnapshot snapshot = _emergence.Value;
            if (EmergenceRules.Presents(snapshot.CurrentStage))
            {
                EmergencePresent(in snapshot);
                if (IsServer && EmergenceTimeline.Finished(_emergenceClock))
                    EmergenceServerFinish();
            }
            else if (_emergencePresenting)
            {
                EmergenceEndPresentation(EmergenceRules.CutShort(snapshot.CurrentStage));
            }
        }

        // After the client's root easing (EnemyAI.Update) and any agent move, so every rendered frame shows the clip's pose and
        // a client hears the emergence from the stand point.
        partial void EmergenceLateUpdate()
        {
            if (!_emergencePresenting)
                return;

            if (_emergenceVisual != null)
                _emergenceVisual.SetPositionAndRotation(_emergencePinPosition, _emergencePinRotation);
            if (_emergenceSoundHeld && creatureSFX != null)
                creatureSFX.transform.position = _emergenceSoundPoint;
        }

        partial void EmergenceNetworkDespawn()
        {
            EmergenceEndPresentation(true);
        }

        partial void EmergenceDestroy()
        {
            EmergenceEndPresentation(true);
        }

        private void EmergencePresent(in EmergenceSnapshot snapshot)
        {
            if (_emergencePresenting)
            {
                _emergenceClock += Time.deltaTime;
                // Unity caps Time.deltaTime, so a client that stalls falls behind; it jumps forward to the server time.
                // The server's own clock is authoritative, and a client ahead of it is left alone.
                if (!IsServer)
                {
                    double elapsed = BroadcastNow - snapshot.Start;
                    if (EmergenceTimeline.Behind(_emergenceClock, elapsed))
                    {
                        _emergenceClock = EmergenceTimeline.ClockAtJoin(elapsed);
                        // Footfalls the jump skipped are not replayed. The emergence sound is not re-seeked: audio runs
                        // on real time, so it is already at the server time.
                        _emergenceSteps = EmergenceTimeline.StepsPassed(_emergenceClock);
                        if (creatureAnimator != null)
                            creatureAnimator.Play(TvExitHash, 0, EmergenceTimeline.NormalizedTime(_emergenceClock));
                    }
                }
            }
            else
            {
                EmergenceStartPresentation(in snapshot);
            }

            // Lowered by the drop's share at this clock, a late joiner's or resynced one included; a TV's zero drop adds nothing.
            _emergencePinPosition = _emergencePinStart + snapshot.Drop * EmergenceTimeline.DescentFraction(_emergenceClock);

            SkinnedMeshRenderer body = _emergenceBody;
            if (body != null)
            {
                // The body alone: the map dot, every collider and the agent stay as the broadcast hid them. Checked
                // each frame, because the broadcast's Manifested callback may run before or after this Update.
                if (body.forceRenderingOff)
                    body.forceRenderingOff = false;

                int shown = EmergenceTimeline.ShownGroups(_emergenceClock);
                if (shown != _emergenceShown)
                {
                    _emergenceShown = shown;
                    for (int i = 0; i < _emergenceWorking.Length; i++)
                    {
                        Transform standIn = _emergenceStandIns[i];
                        _emergenceWorking[i] = EmergenceTimeline.IsShown(shown, _emergenceGroup[i]) || standIn == null
                            ? _emergenceBones[i] : standIn;
                    }

                    body.bones = _emergenceWorking;
                }
            }

            int passed = EmergenceTimeline.StepsPassed(_emergenceClock);
            while (_emergenceSteps < passed)
            {
                _emergenceSteps++;
                AudioClip step = HuntAudio.Steps[Random.Range(0, HuntAudio.Steps.Length)];
                if (step != null && creatureSFX != null)
                    creatureSFX.PlayOneShot(step);
            }
        }

        private void EmergenceStartPresentation(in EmergenceSnapshot snapshot)
        {
            if (!_emergenceBound)
                EmergenceBindRig();

            if (_emergenceBody != null)
            {
                // One child at each bone's origin with scale 0. In its bone's place in the bones array it collapses
                // that bone's vertices to the bone's origin without scaling any child bone.
                int count = _emergenceBones.Length;
                _emergenceStandIns = new Transform[count];
                _emergenceWorking = new Transform[count];
                for (int i = 0; i < count; i++)
                {
                    Transform bone = _emergenceBones[i];
                    if (bone == null)
                        continue;

                    Transform standIn = new GameObject("EmergenceStandIn").transform;
                    standIn.SetParent(bone, false);
                    standIn.localScale = Vector3.zero;
                    _emergenceStandIns[i] = standIn;
                }
            }

            if (_emergenceVisual != null)
            {
                _emergenceVisualLocalPosition = _emergenceVisual.localPosition;
                _emergenceVisualLocalRotation = _emergenceVisual.localRotation;
                // From the snapshot, never this machine's root: a client's root is still easing toward the warped position.
                Quaternion yawRotation = Quaternion.Euler(0f, snapshot.Yaw, 0f);
                _emergencePinStart = snapshot.Position + yawRotation * _emergenceVisualLocalPosition;
                _emergencePinRotation = yawRotation * _emergenceVisualLocalRotation;
            }

            // From the snapshot, never this machine's root, like the pin: the source of the emergence sound and the footfalls
            // stays at the stand point until the presentation ends.
            if (EmergenceRules.HoldsSound(IsServer) && creatureSFX != null)
            {
                Transform source = creatureSFX.transform;
                _emergenceSoundLocalPosition = source.localPosition;
                _emergenceSoundPoint = EmergenceStandPoint(snapshot.Position, snapshot.Yaw, snapshot.Drop, _emergenceSoundLocalPosition);
                source.position = _emergenceSoundPoint;
                _emergenceSoundHeld = true;
            }

            _emergenceClock = EmergenceTimeline.ClockAtJoin(BroadcastNow - snapshot.Start);
            // The source's clip, not a one-shot, so the footfall one-shots do not cut it and a cut-short clip's Stop does.
            // Seeked once here; a later clock correction never re-seeks or replays it.
            AudioClip emerge = HuntAudio.Emerge;
            if (emerge != null && creatureSFX != null && EmergenceTimeline.SoundJoins(_emergenceClock, emerge.length))
            {
                creatureSFX.clip = emerge;
                creatureSFX.loop = false;
                creatureSFX.Play();
                creatureSFX.time = ScreenAudio.Seek(emerge, _emergenceClock);
            }

            // A late joiner plays no footfall already past.
            _emergenceSteps = EmergenceTimeline.StepsPassed(_emergenceClock);
            _emergenceShown = -1;
            _emergencePresenting = true;

            // Played once: TvExit does not loop, has no transitions, and the Animator advances it on the same
            // Time.deltaTime as the clock.
            if (creatureAnimator != null)
            {
                creatureAnimator.speed = 1f;
                creatureAnimator.Play(TvExitHash, 0, EmergenceTimeline.NormalizedTime(_emergenceClock));
            }

            Plugin.Log.LogInfo($"Locust emergence: playing TvExit from {_emergenceClock:0.00} s");
        }

        // A missing part warns and the clip runs without it; the server still finishes on time.
        private void EmergenceBindRig()
        {
            _emergenceBound = true;
            _emergenceVisual = transform.Find(EmergenceVisualPath);
            _emergenceBody = _emergenceVisual != null ? _emergenceVisual.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (_emergenceVisual == null)
                Plugin.Log.LogWarning($"Locust emergence: no {EmergenceVisualPath}; the model is neither shown nor pinned during the clip");
            else if (_emergenceBody == null)
                Plugin.Log.LogWarning($"Locust emergence: no SkinnedMeshRenderer under {EmergenceVisualPath}; the body stays hidden during the clip");
            if (creatureAnimator == null)
                Plugin.Log.LogWarning("Locust emergence: no Animator; TvExit does not play");
            if (_emergenceBody == null)
                return;

            // The getter returns a new copy.
            _emergenceBones = _emergenceBody.bones;
            _emergenceGroup = new int[_emergenceBones.Length];
            int matched = 0;
            for (int i = 0; i < _emergenceBones.Length; i++)
            {
                Transform bone = _emergenceBones[i];
                _emergenceGroup[i] = EmergenceTimeline.GroupOf(bone != null ? bone.name : null);
                matched |= 1 << _emergenceGroup[i];
            }

            for (int group = 0; group < EmergenceTimeline.RestGroup; group++)
            {
                if (!EmergenceTimeline.IsShown(matched, group))
                    Plugin.Log.LogWarning($"Locust emergence: no skinned bone of reveal group {group} ({EmergenceTimeline.GroupBoneNames(group)})");
            }
        }

        // Idempotent; on the destroy path any Unity object may already be gone.
        private void EmergenceEndPresentation(bool cutShort)
        {
            if (!_emergencePresenting)
                return;

            _emergencePresenting = false;
            SkinnedMeshRenderer body = _emergenceBody;
            if (body != null)
                body.bones = _emergenceBones;
            if (_emergenceStandIns != null)
            {
                for (int i = 0; i < _emergenceStandIns.Length; i++)
                {
                    if (_emergenceStandIns[i] != null)
                        Destroy(_emergenceStandIns[i].gameObject);
                }
            }

            _emergenceStandIns = null;
            _emergenceWorking = null;
            if (_emergenceVisual != null)
            {
                _emergenceVisual.localPosition = _emergenceVisualLocalPosition;
                _emergenceVisual.localRotation = _emergenceVisualLocalRotation;
            }

            if (_emergenceSoundHeld)
            {
                _emergenceSoundHeld = false;
                if (creatureSFX != null)
                    creatureSFX.transform.localPosition = _emergenceSoundLocalPosition;
            }

            if (body != null)
                body.forceRenderingOff = !_broadcast.Value.Manifested;

            if (cutShort)
            {
                // Stops the emergence sound and the footfalls and drops the clip. A finished emergence neither stops nor clears
                // creatureSFX: its clip, loop off, ended long before, and the last footfall plays to its end.
                if (creatureSFX != null)
                {
                    creatureSFX.Stop();
                    creatureSFX.clip = null;
                }

                Plugin.Log.LogInfo($"Locust emergence: cut short at {_emergenceClock:0.00} s, bones restored");
                return;
            }

            // Idle at frame 0, evaluated now, so the hunt's first gait cross-fade (later this frame) starts from Idle
            // and not from TvExit's last pose 0.9 m forward.
            if (creatureAnimator != null)
            {
                creatureAnimator.Play(HuntGait.StateName(HuntClip.Idle), 0, 0f);
                creatureAnimator.Update(0f);
            }

            Plugin.Log.LogInfo("Locust emergence: bones restored, body at the root");
        }

        // The log order is the contract: root and distance, bones restored, shown, hunt.
        private void EmergenceServerFinish()
        {
            EmergenceSnapshot snapshot = _emergence.Value;
            snapshot.Stage = (byte)EmergenceStage.Out;
            _emergence.Value = snapshot;
            bool onNavMesh = agent != null && agent.enabled && agent.isOnNavMesh;
            Plugin.Log.LogInfo($"Locust emergence: clip done; root {transform.position} is "
                + $"{Vector3.Distance(transform.position, _emergenceStandPoint):0.00} m from stand point {_emergenceStandPoint}, stand {_emergenceStand}, on NavMesh {onNavMesh}");
            EmergenceEndPresentation(false);
            SetManifested(true);
            Plugin.Log.LogInfo("Locust emergence: shown");
            if (EmergenceRules.HuntsAtEnd(_emergenceStand, onNavMesh))
            {
                Plugin.Log.LogInfo("Locust emergence: hunt begins");
                BeginHunt();
            }
            else
            {
                Plugin.Log.LogWarning($"Locust emergence: no hunt at {transform.position} (searched {EmergenceRules.StandSearchMeters} m "
                    + $"round stand point {_emergenceStandPoint}); stand {_emergenceStand}, on NavMesh {onNavMesh}; it stays shown and inert");
            }
        }
    }
}
