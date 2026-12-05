using System;
using System.Reflection;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    /// <summary>
    /// Optional soft-reflected bridge to <c>Y4NGZBloodFX</c> (<c>com.y4ngz.bloodfx</c>).
    /// Zero compile-time or assembly dependency: binds each static API independently on first use
    /// and degrades cleanly to silent no-ops when BloodFX is absent, older, or disabled.
    /// </summary>
    internal static class LocustBloodFxBridge
    {
        internal const string PluginGuid = "com.y4ngz.bloodfx";
        internal const string ThrowImpactSourceKey = "Creature.ThrowImpact";

        private const string CreatureBloodTypeName = "Y4NGZCompany.Experience.BloodFX.BloodFXCreatureBlood";
        private const string GibApiTypeName = "Y4NGZCompany.Experience.BloodFX.BloodFXGibApi";

        private static bool _resolved;
        private static Func<bool> _creatureBloodAvailable;
        private static Func<int, Vector3, Vector3, Vector3, float, bool> _playImpactSplatter;
        private static Func<bool> _gibApiAvailable;
        private static Func<int, bool> _isBodyGibbed;
        private static Func<int, string, Vector3, Vector3, Vector3, bool> _requestCorpseImpactGib;

        /// <summary>
        /// Client-local directional wall/floor blood splatter. Safe no-op returning false when BloodFX
        /// is absent, older, disabled, or inputs are invalid. Never throws.
        /// </summary>
        internal static bool PlayImpactSplatter(
            int key,
            Vector3 point,
            Vector3 surfaceNormal,
            Vector3 impactVelocity,
            float scale)
        {
            if (!IsFinite(point) || !IsFinite(surfaceNormal) || !IsFinite(impactVelocity)
                || surfaceNormal.sqrMagnitude <= 1e-4f)
            {
                return false;
            }

            try
            {
                EnsureResolved();
                if (_playImpactSplatter == null)
                    return false;
                if (_creatureBloodAvailable != null && !_creatureBloodAvailable())
                    return false;

                return _playImpactSplatter(key, point, surfaceNormal, impactVelocity, scale);
            }
            catch (Exception exception)
            {
                _playImpactSplatter = null;
                _creatureBloodAvailable = null;
                Plugin.Log?.LogWarning(
                    $"[Locust] Disabled optional BloodFX splatter bridge: {exception.GetBaseException().Message}");
                return false;
            }
        }

        /// <summary>
        /// Host-authoritative query: true when BloodFX already certified a Full/Partial/Split/Tear gib
        /// for <paramref name="playerSlot"/>'s current death. Returns false when unavailable or on clients.
        /// </summary>
        internal static bool IsBodyGibbed(int playerSlot)
        {
            if (playerSlot < 0)
                return false;

            try
            {
                EnsureResolved();
                return _isBodyGibbed != null && _isBodyGibbed(playerSlot);
            }
            catch (Exception exception)
            {
                _isBodyGibbed = null;
                Plugin.Log?.LogWarning(
                    $"[Locust] Disabled optional BloodFX IsBodyGibbed bridge: {exception.GetBaseException().Message}");
                return false;
            }
        }

        /// <summary>
        /// Host-authoritative post-death corpse impact detonation/partial-tear request under
        /// <see cref="ThrowImpactSourceKey"/>. Safe no-op returning false on clients or when BloodFX
        /// is absent, older, disabled, or refuses the roll. Never throws.
        /// </summary>
        internal static bool RequestCorpseImpactGib(
            int playerSlot,
            string sourceKey,
            Vector3 impactPoint,
            Vector3 impactNormal,
            Vector3 impactVelocity)
        {
            if (playerSlot < 0 || string.IsNullOrEmpty(sourceKey)
                || !IsFinite(impactPoint) || !IsFinite(impactNormal) || !IsFinite(impactVelocity)
                || impactNormal.sqrMagnitude <= 1e-4f)
            {
                return false;
            }

            try
            {
                EnsureResolved();
                if (_requestCorpseImpactGib == null)
                    return false;
                if (_gibApiAvailable != null && !_gibApiAvailable())
                    return false;

                return _requestCorpseImpactGib(playerSlot, sourceKey, impactPoint, impactNormal, impactVelocity);
            }
            catch (Exception exception)
            {
                _requestCorpseImpactGib = null;
                _gibApiAvailable = null;
                Plugin.Log?.LogWarning(
                    $"[Locust] Disabled optional BloodFX corpse-gib bridge: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static void EnsureResolved()
        {
            if (_resolved)
                return;

            _resolved = true;
            try
            {
                if (!LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly assembly))
                    return;

                BindCreatureBlood(assembly);
                BindGibApi(assembly);

                if (_playImpactSplatter != null || _requestCorpseImpactGib != null || _isBodyGibbed != null)
                {
                    Plugin.Log?.LogInfo(
                        $"[Locust] Optional BloodFX bridge bound (splatter={_playImpactSplatter != null}, corpseGib={_requestCorpseImpactGib != null}, isBodyGibbed={_isBodyGibbed != null}).");
                }
            }
            catch (Exception exception)
            {
                _creatureBloodAvailable = null;
                _playImpactSplatter = null;
                _gibApiAvailable = null;
                _isBodyGibbed = null;
                _requestCorpseImpactGib = null;
                Plugin.Log?.LogWarning(
                    $"[Locust] Optional BloodFX bridge resolution failed: {exception.GetBaseException().Message}");
            }
        }

        private static void BindCreatureBlood(Assembly assembly)
        {
            Type creatureBlood = assembly.GetType(CreatureBloodTypeName, false);
            if (creatureBlood == null)
                return;

            _creatureBloodAvailable = BindStaticBoolProperty(creatureBlood, "IsAvailable");
            MethodInfo splatter = creatureBlood.GetMethod(
                "PlayImpactSplatter",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(int), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float) },
                null);
            if (splatter != null && splatter.ReturnType == typeof(bool))
            {
                _playImpactSplatter = (Func<int, Vector3, Vector3, Vector3, float, bool>)Delegate.CreateDelegate(
                    typeof(Func<int, Vector3, Vector3, Vector3, float, bool>),
                    splatter);
            }
        }

        private static void BindGibApi(Assembly assembly)
        {
            Type gibApi = assembly.GetType(GibApiTypeName, false);
            if (gibApi == null)
                return;

            _gibApiAvailable = BindStaticBoolProperty(gibApi, "IsAvailable");

            MethodInfo isBodyGibbed = gibApi.GetMethod(
                "IsBodyGibbed",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(int) },
                null);
            if (isBodyGibbed != null && isBodyGibbed.ReturnType == typeof(bool))
            {
                _isBodyGibbed = (Func<int, bool>)Delegate.CreateDelegate(
                    typeof(Func<int, bool>),
                    isBodyGibbed);
            }

            MethodInfo requestCorpse = gibApi.GetMethod(
                "RequestCorpseImpactGib",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(int), typeof(string), typeof(Vector3), typeof(Vector3), typeof(Vector3) },
                null);
            if (requestCorpse != null && requestCorpse.ReturnType == typeof(bool))
            {
                _requestCorpseImpactGib = (Func<int, string, Vector3, Vector3, Vector3, bool>)Delegate.CreateDelegate(
                    typeof(Func<int, string, Vector3, Vector3, Vector3, bool>),
                    requestCorpse);
            }
        }

        private static Func<bool> BindStaticBoolProperty(Type type, string propertyName)
        {
            PropertyInfo prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
            MethodInfo getter = prop != null && prop.PropertyType == typeof(bool) ? prop.GetGetMethod() : null;
            return getter != null ? (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter) : null;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}
