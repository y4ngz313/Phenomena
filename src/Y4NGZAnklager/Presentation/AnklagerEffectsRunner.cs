using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Everything this machine draws or plays that is not tied to one Anklager: its own player's guilt effects and
    /// flash, and the bursts. One instance, made on the first message on its own object, so a burst or a fading
    /// flash outlives the Anklager that caused it. It switches itself off, releasing its screen objects, lights
    /// and sources, once nothing shows or plays; the next message switches it on again.
    /// </summary>
    internal sealed partial class AnklagerEffectsRunner : MonoBehaviour
    {
        private static AnklagerEffectsRunner _instance;

        internal static AnklagerEffectsRunner Get()
        {
            if (_instance == null)
            {
                var host = new GameObject("AnklagerEffects") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(host);
                _instance = host.AddComponent<AnklagerEffectsRunner>();
            }

            _instance.enabled = true;
            return _instance;
        }

        /// <summary>
        /// This machine's own player's eased guilt intensity, before the personal strength; 0 at once while that
        /// player is dead, spectating or not controlled, and while the runner is off.
        /// </summary>
        internal static float LocalIntensity
        {
            get
            {
                bool running = _instance != null && _instance.enabled;
                return AnklagerPresentationGuilt.LocalIntensity(LocalLivingPlayer() != null, running, running ? _instance._intensity : 0f);
            }
        }

        /// <summary>Round boundary: every guilt effect, flash and burst stops at once.</summary>
        internal static void ResetAll()
        {
            if (_instance != null)
                _instance.enabled = false;
        }

        /// <summary>This machine's own player while alive and controlled; null while dead, spectating or not in a game.</summary>
        private static PlayerControllerB LocalLivingPlayer()
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            return local != null && local.isPlayerControlled && !local.isPlayerDead ? local : null;
        }

        private void Update()
        {
            try
            {
                float now = Time.time;
                UpdateGuilt(Time.deltaTime, now);
                UpdateBursts(now);
                if (GuiltIdle() && _burstCount == 0)
                    enabled = false;
            }
            catch (System.Exception e)
            {
                AnklagerAI.Fault("EffectsRunner.Update", e);
            }
        }

        private void LateUpdate()
        {
            try { DrawBursts(Time.time); }
            catch (System.Exception e) { AnklagerAI.Fault("EffectsRunner.LateUpdate", e); }
        }

        // Disabling releases everything, so a reset or an idle runner leaves no overlay, volume, light or sound.
        private void OnDisable()
        {
            ClearGuilt();
            ClearBursts();
        }

        private void OnDestroy()
        {
            ClearGuilt();
            ClearBursts();
            if (_instance == this)
                _instance = null;
        }
    }
}
