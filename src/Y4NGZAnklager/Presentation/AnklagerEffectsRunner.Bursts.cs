using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using B = Y4NGZAnklager.AnklagerPresentationBursts;

namespace Y4NGZAnklager
{
    // The bursts of light every machine draws: a point light and the glow sprite, each fading over the burst's
    // length. A blast also shakes the screen of this machine's player when it is in range.
    internal sealed partial class AnklagerEffectsRunner
    {
        private const int MaxBursts = 16;
        // The lights the bursts share; a burst that finds none free shows its sprite only.
        private const int MaxBurstLights = 4;

        private struct Burst
        {
            internal AnklagerBurst Kind;
            internal Vector3 Position;
            internal float Scale;
            internal float Start;
            internal int Light;
        }

        private readonly Burst[] _bursts = new Burst[MaxBursts];
        private int _burstCount;
        private readonly GameObject[] _lightObjects = new GameObject[MaxBurstLights];
        private readonly Light[] _lights = new Light[MaxBurstLights];
        private readonly HDAdditionalLightData[] _lightData = new HDAdditionalLightData[MaxBurstLights];
        private readonly bool[] _lightTaken = new bool[MaxBurstLights];

        internal void ReceiveBurst(AnklagerBurst kind, Vector3 position, float scale)
        {
            if (_burstCount == MaxBursts)
                RemoveBurst(0);

            _bursts[_burstCount++] = new Burst { Kind = kind, Position = position, Scale = scale, Start = Time.time, Light = -1 };
            Shake(kind, position, scale);
        }

        private static void Shake(AnklagerBurst kind, Vector3 position, float scale)
        {
            PlayerControllerB local = LocalLivingPlayer();
            HUDManager hud = HUDManager.Instance;
            if (local == null || hud == null)
                return;

            float amplitude = B.ShakeAmplitude(kind, scale, Vector3.Distance(local.transform.position, position), Plugin.ModConfig.BlastRange.Value);
            int shake = B.VanillaShake(amplitude);
            if (shake >= 0)
                hud.ShakeCamera((ScreenShakeType)shake);
        }

        private void UpdateBursts(float now)
        {
            if (_burstCount == 0)
                return;

            AnklagerConfig config = Plugin.ModConfig;
            bool lightsOn = config.LightsEnabled.Value;
            float lightIntensity = config.LightIntensity.Value;
            for (int k = _burstCount - 1; k >= 0; k--)
            {
                ref Burst burst = ref _bursts[k];
                float p = B.Progress(burst.Kind, now - burst.Start);
                if (p >= 1f)
                {
                    RemoveBurst(k);
                    continue;
                }

                if (!lightsOn)
                {
                    ReleaseLight(ref burst);
                    continue;
                }

                if (burst.Light < 0)
                    burst.Light = TakeLight();
                if (burst.Light < 0)
                    continue;

                HDAdditionalLightData data = _lightData[burst.Light];
                _lightObjects[burst.Light].transform.position = burst.Position;
                data.SetIntensity(AnklagerPresentationGlow.Lumens(B.LightBrightness(burst.Kind, burst.Scale, p, lightIntensity)), LightUnit.Lumen);
                data.SetRange(B.LightRadius(burst.Kind, burst.Scale, p));
            }
        }

        private void DrawBursts(float now)
        {
            Material material = _burstCount > 0 ? AnklagerGlowSprite.Glow : null;
            if (material == null)
                return;

            float body = AnklagerCreatureView.BodyScale;
            for (int k = 0; k < _burstCount; k++)
            {
                Burst burst = _bursts[k];
                float p = B.Progress(burst.Kind, now - burst.Start);
                if (p < 1f)
                    AnklagerGlowSprite.Draw(material, burst.Position, B.SpriteSide(burst.Kind, burst.Scale, p, body), B.SpriteColour, B.SpriteAlpha(p));
            }
        }

        private void RemoveBurst(int index)
        {
            ReleaseLight(ref _bursts[index]);
            _burstCount--;
            for (int k = index; k < _burstCount; k++)
                _bursts[k] = _bursts[k + 1];
        }

        private int TakeLight()
        {
            for (int i = 0; i < MaxBurstLights; i++)
            {
                if (_lightTaken[i])
                    continue;

                if (_lightObjects[i] == null)
                    CreateLight(i);

                _lightTaken[i] = true;
                _lights[i].enabled = true;
                return i;
            }

            return -1;
        }

        private void ReleaseLight(ref Burst burst)
        {
            if (burst.Light < 0)
                return;

            _lightTaken[burst.Light] = false;
            if (_lights[burst.Light] != null)
                _lights[burst.Light].enabled = false;
            burst.Light = -1;
        }

        private void CreateLight(int index)
        {
            var host = new GameObject("AnklagerBurstLight");
            host.transform.SetParent(transform, false);
            var colour = new Color(B.LightColour[0], B.LightColour[1], B.LightColour[2]);
            Light light = host.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = colour;
            light.shadows = LightShadows.None;
            light.enabled = false;
            HDAdditionalLightData data = host.AddComponent<HDAdditionalLightData>();
            data.SetColor(colour);
            data.EnableShadows(false);
            _lightObjects[index] = host;
            _lights[index] = light;
            _lightData[index] = data;
        }

        // Idempotent and cheap when nothing exists.
        private void ClearBursts()
        {
            _burstCount = 0;
            for (int i = 0; i < MaxBurstLights; i++)
            {
                if (_lightObjects[i] != null)
                    Destroy(_lightObjects[i]);
                _lightObjects[i] = null;
                _lights[i] = null;
                _lightData[i] = null;
                _lightTaken[i] = false;
            }
        }
    }
}
