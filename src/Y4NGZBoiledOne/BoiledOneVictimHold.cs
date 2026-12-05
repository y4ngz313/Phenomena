using System.Collections.Generic;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The victim's side of the kill, on the machine that controls the victim only. It follows
    /// Y4NGZCreepyDoll's HushdollVictimHold, in the same order of operations where the two overlap,
    /// and is added to the creature at runtime by <see cref="BoiledOneKill"/>. At execution order
    /// 10000 its Update samples the camera after PlayerControllerB.Update and its LateUpdate writes
    /// after PlayerControllerB.LateUpdate, so its writes are what the camera renders. While held,
    /// the view sits on the rig's <c>camera</c> bone: the camera's rotation and the camera
    /// container's position are the only vanilla transforms written, the player's own body and held
    /// item are hidden from this machine's view through <see cref="Renderer.forceRenderingOff"/>, two
    /// lights on the rig light the creature's face, look and move input are taken through
    /// <see cref="PlayerInputLock"/>, the player's other inputs are refused by
    /// <see cref="Patches.BoiledOneKillInputPatches"/> through <see cref="HoldsLocalPlayer"/>, and
    /// vanilla's <c>throwingObject</c> flag is held true so other mods' direct slot keys refuse too
    /// (a drop or placement already under way keeps vanilla's own block until vanilla ends it). A
    /// player whose input another creature, mod or vanilla enemy already holds is left to it: the
    /// hold does not start. The clock plays the clip's cues through
    /// <see cref="BoiledOneVictimEffects"/> and decides each frame's step with
    /// <see cref="BoiledOneKillTimeline.VictimStep"/>. A frame whose camera another mod owns gets
    /// no view write. The kill hands the view back two frames before it calls KillPlayer, so the
    /// items vanilla's death drops start from the player's own eye. Every way out (finish, abort,
    /// round reset, despawn, OnDisable, OnDestroy) gives the view, body, lights and input back. The
    /// local player has one hold at a time across every Boiled One: a new one first aborts the
    /// running one.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    internal sealed class BoiledOneVictimHold : MonoBehaviour
    {
        private const string InputLockHolder = "Y4NGZBoiledOne";
        private const string CameraBoneName = "camera";
        private const string FaceLightBoneName = "facelight";
        private const string AttackState = "Attack";
        private const string IdleState = "Idle";
        // The mod's 240 Source units at 0.01905 m a unit.
        private const float CameraLightRangeMetres = 240f * 0.01905f;
        // The mod's 160 Source units at 0.01905 m a unit.
        private const float FaceLightRangeMetres = 160f * 0.01905f;
        // Low-key moody warm/crimson execution lights (replacing blown-out 500/1000 lm Source lights).
        // Face light adds warm crimson close glow with subtle wet specular; camera light gives soft
        // warm-neutral fill with affectSpecular=false and volumetricDimmer=0 to eliminate washout and fog lines.
        private const float CameraLightLumens = 105f;
        private const float FaceLightLumens = 30f;
        private static readonly Color CameraLightColor = new Color(1.0f, 0.85f, 0.80f);
        private static readonly Color FaceLightColor = new Color(1.0f, 0.55f, 0.45f);
        // Frames from handing the view back to KillPlayer: the held item's LateUpdate and the
        // player's, which places the arms from the camera container, run in no fixed order, so one
        // frame later the item may still sit where the held view put it.
        private const int KillDelayFrames = 2;

        // Vanilla's private "dropping an item" flag. While it is true, vanilla's scroll and
        // utility-slot keys, other mods' slot keys that copy vanilla's guard, drop, the item's Q/E,
        // secondary and tertiary use, inspect and interact all refuse; KillPlayer and the item drop
        // at death never read it.
        private static readonly AccessTools.FieldRef<PlayerControllerB, bool> VanillaThrowingObject =
            AccessTools.FieldRefAccess<PlayerControllerB, bool>("throwingObject");

        // The local player's running hold, whichever creature it is on; null while nothing is held.
        private static BoiledOneVictimHold _active;

        private bool _bonesResolved;
        private Transform _cameraBone;
        private Transform _faceLightBone;
        private PlayerControllerB _player;
        private IBoiledOneHaunt _haunt;
        private Animator _animator;
        private GameObject _cameraLight;
        private GameObject _faceLight;
        private struct MutedLight
        {
            public Light Light;
            public bool WasEnabled;
            public FlashlightItem OwnerFlashlight;
        }

        // The player's body, LODs, arms and held item, as they were at Begin.
        private readonly List<Renderer> _bodyRenderers = new List<Renderer>();
        // Victim helmet and held/pocketed flashlight lights muted during the execution hold.
        private readonly List<MutedLight> _mutedLights = new List<MutedLight>(8);
        private readonly List<Light> _itemLightsScratch = new List<Light>(4);
        private bool _flashlightsMuted;
        private bool _bodyHidden;
        private bool _running;
        private bool _killed;
        private BoiledOneKillTrigger _killTrigger;
        // Kill frames since the one that handed the view back; negative until then.
        private int _framesSinceViewReturned;
        private bool _clockStarted;
        // Vanilla's throwingObject was already true when the hold started (a drop or placement under
        // way) and vanilla has not cleared it since; End then leaves the flag to vanilla's reply.
        private bool _vanillaThrowPending;
        private float _seconds;
        private float _previousSeconds;
        private Vector3 _savedContainerLocalPosition;
        private Quaternion _savedCameraLocalRotation;
        // The camera's localPosition as this frame's player Update left it.
        private int _sampleFrame = int.MinValue;
        private Vector3 _sampleCameraLocalPosition;

        /// <summary>
        /// Whether a hold is running on <paramref name="player"/>. The input patches ask this on every
        /// key press for the whole session, so it reads two static fields and nothing else.
        /// </summary>
        internal static bool HoldsLocalPlayer(PlayerControllerB player)
        {
            BoiledOneVictimHold active = _active;
            return active != null && active._running && ReferenceEquals(active._player, player);
        }

        private bool ViewReturned => _framesSinceViewReturned >= 0;

        /// <summary>
        /// Takes <paramref name="player"/>'s view and input for one kill. A hold still running, on
        /// this creature or another, is aborted first, so this one records the player's own view.
        /// Records everything the hold changes before changing it, and takes the input lock last, once
        /// the hold runs and its End would release it. Does nothing for a player that is not this
        /// machine's own, without the rig's camera and facelight bones, or while another holder has
        /// the player's input. A player in an emote is stopped as vanilla stops one, a hold-to-use
        /// item running in the player's hand is released as vanilla's own release does
        /// (<see cref="StopHeldItem"/>), and a hold-to-use interaction in progress is cancelled as
        /// vanilla cancels one (<see cref="StopHoldInteraction"/>), before the first held frame.
        /// </summary>
        internal void Begin(PlayerControllerB player, IBoiledOneHaunt haunt, Animator animator,
            BoiledOneKillTrigger trigger = BoiledOneKillTrigger.Exhaustion)
        {
            BoiledOneVictimHold previous = _active;
            if (previous != null && previous._running)
                previous.End(aborted: true);

            GameNetworkManager game = GameNetworkManager.Instance;
            if (player == null || haunt == null || game == null || player != game.localPlayerController || !player.IsOwner
                || player.gameplayCamera == null || player.cameraContainerTransform == null)
            {
                return;
            }

            ResolveBones();
            if (_cameraBone == null || _faceLightBone == null)
                return;

            if (PlayerInputLock.IsHeldExternally(player))
            {
                Plugin.Log.LogInfo("[" + PluginInfo.PLUGIN_NAME + "] Another holder has the victim's input; the kill sequence does not start.");
                return;
            }

            _player = player;
            _haunt = haunt;
            _animator = animator;
            _killTrigger = trigger;
            _savedContainerLocalPosition = player.cameraContainerTransform.localPosition;
            _savedCameraLocalRotation = player.gameplayCamera.transform.localRotation;
            CollectBodyRenderers(player);
            _bodyHidden = false;
            _cameraLight = CreateLight("BoiledOneCameraLight", _cameraBone, CameraLightRangeMetres,
                CameraLightLumens, CameraLightColor, affectSpecular: false);
            _faceLight = CreateLight("BoiledOneFaceLight", _faceLightBone, FaceLightRangeMetres,
                FaceLightLumens, FaceLightColor, affectSpecular: true);
            if (_animator != null)
                _animator.Play(AttackState, 0, 0f);
            _seconds = 0f;
            // Negative, so the clip start is due on the first frame.
            _previousSeconds = -1f;
            _clockStarted = false;
            _killed = false;
            _framesSinceViewReturned = -1;
            _sampleFrame = int.MinValue;
            _running = true;
            _active = this;
            enabled = true;
            // Read after any previous hold's End; set as soon as the hold runs, so End matches it on every way out.
            _vanillaThrowPending = VanillaThrowingObject(player);
            VanillaThrowingObject(player) = true;
            if (!PlayerInputLock.Acquire(player, InputLockHolder))
            {
                End(aborted: true);
                return;
            }

            // As vanilla's Update ends an emote whose conditions no longer hold, so teammates see the
            // victim stand still.
            if (player.performingEmote)
            {
                player.performingEmote = false;
                player.StopPerformingEmoteServerRpc();
                player.timeSinceStartingEmote = 0f;
            }

            StopHeldItem(player);
            StopHoldInteraction(player);
            // Mute flashlights after StopHeldItem so any active hold-to-use light stopped there is not re-enabled on abort.
            MuteFlashlights(player);
        }

        /// <summary>
        /// Releases the use button of the item in <paramref name="player"/>'s hand when
        /// <see cref="BoiledOneKillTimeline.StopsHeldItemAtStart"/> says so, through the call vanilla's
        /// ActivateItem_canceled makes: a jetpack's thrust, spraying, inhaling, rocking or a
        /// held-up mask stop. A shovel (stop and yield signs too) and a home-made flashbang are left
        /// as they are, because their release swings or throws.
        /// </summary>
        private static void StopHeldItem(PlayerControllerB player)
        {
            GrabbableObject item = player.currentlyHeldObjectServer;
            if (!player.isHoldingObject || item == null || player.isPlayerDead)
                return;

            if (BoiledOneKillTimeline.StopsHeldItemAtStart(holdToUse: item.itemProperties.holdButtonUse,
                    inUse: item.isBeingUsed, releaseActs: item is Shovel || item is StunGrenadeItem))
            {
                // The hold refuses the player's own release, so the item would run to its end.
                item.UseItemOnClient(buttonDown: false);
            }
        }

        /// <summary>
        /// Cancels a hold-to-use interaction the player is holding, with the statements of
        /// vanilla's private StopHoldInteractionOnTrigger: the HUD fill emptied and both hovered
        /// triggers told the hold stopped. The interact prefix refuses ClickHoldInteraction for the
        /// whole hold, so vanilla never makes that reset itself.
        /// </summary>
        private static void StopHoldInteraction(PlayerControllerB player)
        {
            if (!player.isHoldingInteract)
                return;

            player.isHoldingInteract = false;
            if (HUDManager.Instance != null)
                HUDManager.Instance.holdFillAmount = 0f;
            if (player.previousHoveringOverTrigger != null)
                player.previousHoveringOverTrigger.StopInteraction();
            if (player.hoveringOverTrigger != null)
                player.hoveringOverTrigger.StopInteraction();
        }

        /// <summary>Round reset: aborts the local player's running hold, if any.</summary>
        internal static void ReleaseActive()
        {
            BoiledOneVictimHold active = _active;
            _active = null;
            if (active != null)
                active.End(aborted: true);
        }

        private void Update()
        {
            if (!_running || _player == null || _player.gameplayCamera == null)
                return;

            _sampleFrame = Time.frameCount;
            _sampleCameraLocalPosition = _player.gameplayCamera.transform.localPosition;
        }

        private void LateUpdate()
        {
            if (!_running)
                return;

            PlayerControllerB player = _player;
            if (player == null || player.gameplayCamera == null || player.cameraContainerTransform == null)
            {
                End(aborted: true);
                return;
            }

            // Re-asserted every frame, as the registry allows: other code writes the flags on its own edges.
            PlayerInputLock.Acquire(player, InputLockHolder);
            // Only this hold sets it true while held (the drop inputs are refused), so false here means
            // vanilla's own drop or throw ended since the last frame.
            if (!VanillaThrowingObject(player))
                _vanillaThrowPending = false;
            VanillaThrowingObject(player) = true;

            if (_clockStarted)
                _seconds += Time.deltaTime;
            _clockStarted = true;

            GameNetworkManager game = GameNetworkManager.Instance;
            bool stillKilling = _haunt.Phase == BoiledOnePhase.Killing && _haunt.IsLocalTarget
                && ReferenceEquals(_haunt.Target, player);
            bool controlled = player.isPlayerControlled && player.IsOwner && game != null
                && player == game.localPlayerController;
            BoiledOneVictimStep step = BoiledOneKillTimeline.VictimStep(_seconds, _killed, stillKilling,
                player.isPlayerDead, controlled, player.isInHangarShipRoom);
            if (step == BoiledOneVictimStep.Abort)
            {
                End(aborted: true);
                return;
            }

            if (step == BoiledOneVictimStep.Finish)
            {
                End(aborted: false);
                return;
            }

            PlayCues(BoiledOneKillTimeline.CuesDue(_previousSeconds, _seconds), _killTrigger);
            _previousSeconds = _seconds;

            if (step == BoiledOneVictimStep.Kill)
                Kill(player);
            else if (!_killed && !ViewReturned)
                HoldView(player);
        }

        private static void PlayCues(BoiledOneKillCues cues, BoiledOneKillTrigger trigger)
        {
            if ((cues & BoiledOneKillCues.Down) != 0)
            {
                if (BoiledOneKillTimeline.ShouldUseProximityLungeFlash(trigger))
                    BoiledOneVictimEffects.LungeFlashIntoFade();
                else
                    BoiledOneVictimEffects.FadeFromBlack();
                BoiledOneVictimEffects.Play("down");
            }

            if ((cues & BoiledOneKillCues.Speak) != 0)
                BoiledOneVictimEffects.Play("attack speak");
            if ((cues & BoiledOneKillCues.Heartbeat) != 0)
                BoiledOneVictimEffects.Play("heartbeat");
            if ((cues & BoiledOneKillCues.HorrorFx) != 0)
            {
                BoiledOneVictimEffects.Play("finalattack");
                BoiledOneVictimEffects.Play("scaryattacksound");
            }
        }

        /// <summary>
        /// One held frame: the view on the camera bone with the player's body hidden, or, on a frame
        /// whose camera another mod has moved, the body shown and no transform written.
        /// </summary>
        private void HoldView(PlayerControllerB player)
        {
            Transform camera = player.gameplayCamera.transform;
            if (CameraMovedByAnotherOwner(camera))
            {
                SetBodyHidden(false);
                return;
            }

            SetBodyHidden(true);
            Transform container = player.cameraContainerTransform;
            // The camera bone looks along its local -X with +Z up.
            camera.rotation = Quaternion.LookRotation(-_cameraBone.right, _cameraBone.forward);
            container.localPosition = _savedContainerLocalPosition;
            container.position += _cameraBone.position - camera.position;
        }

        /// <summary>
        /// Whether another mod has moved the camera this frame: its localPosition is more than
        /// <see cref="HeldViewMath.ExternalCameraMoveMetres"/> from where this frame's player Update left it. The
        /// hold never writes the camera's localPosition, so its own writes never read as a move.
        /// Without this frame's sample it is false.
        /// </summary>
        private bool CameraMovedByAnotherOwner(Transform camera)
        {
            if (_sampleFrame != Time.frameCount)
                return false;

            return PlayerLook.CameraMovedByAnotherOwner(camera, _sampleCameraLocalPosition);
        }

        /// <summary>
        /// The kill. Vanilla's death drops the held items and reads the eye where they are, and both
        /// follow the camera on the owner's machine, so the first Kill frame hands the view back,
        /// under a fade that is already black, and KillPlayer runs <see cref="KillDelayFrames"/>
        /// frames later, once the held item has followed the camera back. A death vanilla refuses
        /// ends the hold as an abort.
        /// </summary>
        private void Kill(PlayerControllerB player)
        {
            if (!ViewReturned)
            {
                RestoreView(player);
                SetBodyHidden(false);
                RestoreFlashlights(player);
                BoiledOneVictimEffects.FadeFromBlack();
                _framesSinceViewReturned = 0;
                return;
            }

            _framesSinceViewReturned++;
            if (_framesSinceViewReturned < KillDelayFrames)
                return;

            player.KillPlayer(Vector3.zero, spawnBody: true, CauseOfDeath.Unknown, 0);
            if (player.isPlayerDead)
            {
                _killed = true;
                BoiledOneVictimEffects.Play("dead");
                return;
            }

            Plugin.Log.LogWarning($"[{PluginInfo.PLUGIN_NAME}] KillPlayer left the victim alive " +
                                  $"(AllowPlayerDeath={player.AllowPlayerDeath()}); the kill sequence ends.");
            End(aborted: true);
        }

        /// <summary>
        /// Gives everything back, in this order: vanilla's throwingObject flag (false, never a saved
        /// value, which could leave it true for good; left alone while a drop or placement that was
        /// under way at the start is still pending, since vanilla's own reply clears it), the body,
        /// the view (unless the kill already handed it back), the lights, the input lock and the
        /// creature's Idle state. An abort also clears the overlay and the sounds at once; a finish
        /// leaves the death fade and sound to run out. Every way out comes through here.
        /// Idempotent: a hold already ended touches nothing.
        /// </summary>
        private void End(bool aborted)
        {
            if (!_running)
                return;

            _running = false;
            if (_active == this)
                _active = null;
            PlayerControllerB player = _player;
            // First, before anything that could throw: a flag left true refuses every item input for good.
            if (player != null && !_vanillaThrowPending)
                VanillaThrowingObject(player) = false;
            _vanillaThrowPending = false;
            SetBodyHidden(false);
            if (!ViewReturned && player != null)
                RestoreView(player);
            RestoreFlashlights(player);
            DestroyLights();
            PlayerInputLock.Release(player, InputLockHolder);
            // An inactive animator restarts in its default state, Idle, when it is enabled again.
            if (_animator != null && _animator.isActiveAndEnabled)
                _animator.Play(IdleState, 0, 0f);
            if (aborted)
                BoiledOneVictimEffects.Clear();

            _player = null;
            _haunt = null;
            _animator = null;
            _bodyRenderers.Clear();
            _mutedLights.Clear();
            enabled = false;
        }

        private void RestoreView(PlayerControllerB player)
        {
            if (player.cameraContainerTransform != null)
                player.cameraContainerTransform.localPosition = _savedContainerLocalPosition;
            if (player.gameplayCamera != null)
                player.gameplayCamera.transform.localRotation = _savedCameraLocalRotation;
        }

        private void CollectBodyRenderers(PlayerControllerB player)
        {
            // Fills the list, cleared first, with the held item's renderers.
            GrabbableObject held = player.currentlyHeldObjectServer;
            if (held != null)
                held.GetComponentsInChildren(true, _bodyRenderers);
            else
                _bodyRenderers.Clear();

            AddBodyRenderer(player.thisPlayerModel);
            AddBodyRenderer(player.thisPlayerModelLOD1);
            AddBodyRenderer(player.thisPlayerModelLOD2);
            AddBodyRenderer(player.thisPlayerModelArms);
        }

        private void AddBodyRenderer(Renderer renderer)
        {
            if (renderer != null)
                _bodyRenderers.Add(renderer);
        }

        /// <summary>
        /// Hides or shows every collected renderer that still exists, through forceRenderingOff,
        /// which vanilla never writes. Does nothing when they are already in that state.
        /// </summary>
        private void SetBodyHidden(bool hidden)
        {
            if (_bodyHidden == hidden)
                return;

            _bodyHidden = hidden;
            for (int i = 0; i < _bodyRenderers.Count; i++)
            {
                Renderer renderer = _bodyRenderers[i];
                if (renderer != null)
                    renderer.forceRenderingOff = hidden;
            }
        }

        /// <summary>Finds the camera and facelight bones once per component; their names are unique in the rig.</summary>
        private void ResolveBones()
        {
            if (_bonesResolved)
                return;

            _bonesResolved = true;
            Transform[] transforms = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform bone = transforms[i];
                string boneName = bone.name;
                if (boneName == CameraBoneName)
                    _cameraBone = bone;
                else if (boneName == FaceLightBoneName)
                    _faceLightBone = bone;
            }

            if (_cameraBone == null || _faceLightBone == null)
                Plugin.Log.LogWarning($"[{PluginInfo.PLUGIN_NAME}] The camera or facelight bone is missing; the kill sequence will not show.");
        }

        // Temporarily disables active victim helmet lights and held/pocketed flashlight lights so they
        // do not blow out the low-key execution lighting; restored before KillPlayer or on any exit path.
        private void MuteFlashlights(PlayerControllerB player)
        {
            _mutedLights.Clear();
            _flashlightsMuted = false;

            FlashlightItem helmetOwner = ResolveHelmetFlashlightOwner(player);
            Light[] helmetLights = player.allHelmetLights;
            if (helmetLights != null)
            {
                for (int i = 0; i < helmetLights.Length; i++)
                {
                    Light light = helmetLights[i];
                    // Only the active helmetLight is owned by the vanilla pocketed/held flashlight;
                    // other entries (e.g. modded helmet lights) must not be gated by its battery state.
                    TryMuteLight(light, light == player.helmetLight ? helmetOwner : null);
                }
            }

            TryMuteLight(player.helmetLight, helmetOwner);
            MuteItemLights(player.currentlyHeldObjectServer);
            MuteItemLights(ActivePocketedFlashlight(player));
            _flashlightsMuted = _mutedLights.Count > 0;
        }

        private void MuteItemLights(GrabbableObject item)
        {
            if (item == null)
                return;

            FlashlightItem flashlightOwner = item as FlashlightItem;
            _itemLightsScratch.Clear();
            item.GetComponentsInChildren(true, _itemLightsScratch);
            for (int i = 0; i < _itemLightsScratch.Count; i++)
                TryMuteLight(_itemLightsScratch[i], flashlightOwner);
            _itemLightsScratch.Clear();
        }

        private void TryMuteLight(Light light, FlashlightItem owner)
        {
            if (light == null || !light.enabled)
                return;

            for (int i = 0; i < _mutedLights.Count; i++)
            {
                if (_mutedLights[i].Light == light)
                    return;
            }

            _mutedLights.Add(new MutedLight
            {
                Light = light,
                WasEnabled = true,
                OwnerFlashlight = owner,
            });
            light.enabled = false;
        }

        private void RestoreFlashlights(PlayerControllerB player)
        {
            if (!_flashlightsMuted)
                return;

            _flashlightsMuted = false;
            bool playerDead = player == null || player.isPlayerDead;
            for (int i = 0; i < _mutedLights.Count; i++)
            {
                MutedLight entry = _mutedLights[i];
                if (entry.Light == null)
                    continue;

                bool hasOwner = entry.OwnerFlashlight != null;
                bool ownerInUse = hasOwner && entry.OwnerFlashlight.isBeingUsed;
                if (BoiledOneKillTimeline.ShouldRestoreMutedLight(entry.WasEnabled, playerDead, hasOwner, ownerInUse))
                    entry.Light.enabled = true;
            }

            _mutedLights.Clear();
        }

        // Vanilla never clears player.pocketedFlashlight or FlashlightItem.usingPlayerHelmetLight on
        // discard/death, so verify Unity liveness AND current ownership before trusting the reference.
        private static GrabbableObject ActivePocketedFlashlight(PlayerControllerB player)
        {
            GrabbableObject pocketed = player.pocketedFlashlight;
            return pocketed != null && pocketed.isHeld && pocketed.playerHeldBy == player ? pocketed : null;
        }

        private static FlashlightItem ResolveHelmetFlashlightOwner(PlayerControllerB player)
        {
            GrabbableObject pocketedObj = ActivePocketedFlashlight(player);
            if (pocketedObj != null && pocketedObj is FlashlightItem pocketed && pocketed.usingPlayerHelmetLight)
                return pocketed;

            GrabbableObject heldObj = player.currentlyHeldObjectServer;
            if (heldObj != null && heldObj is FlashlightItem held && held.usingPlayerHelmetLight)
                return held;

            return null;
        }

        /// <summary>A low-key HDRP point light without shadows or volumetric fog, at <paramref name="bone"/>'s origin.</summary>
        private static GameObject CreateLight(string name, Transform bone, float range, float lumens, Color color, bool affectSpecular)
        {
            var go = new GameObject(name);
            go.transform.SetParent(bone, false);

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = range;
            light.color = color;
            light.shadows = LightShadows.None;

            var hdLight = go.AddComponent<HDAdditionalLightData>();
            hdLight.SetRange(range);
            hdLight.SetColor(color);
            hdLight.EnableShadows(false);
            hdLight.volumetricDimmer = 0f;
            hdLight.affectsVolumetric = false;
            hdLight.affectSpecular = affectSpecular;
            hdLight.SetIntensity(lumens, LightUnit.Lumen);
            return go;
        }

        private void DestroyLights()
        {
            if (_cameraLight != null)
                Destroy(_cameraLight);
            if (_faceLight != null)
                Destroy(_faceLight);
            _cameraLight = null;
            _faceLight = null;
        }

        private void OnDisable()
        {
            End(aborted: true);
        }

        private void OnDestroy()
        {
            End(aborted: true);
        }
    }
}
