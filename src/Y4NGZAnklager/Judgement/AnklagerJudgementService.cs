using System;
using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>The judgement seam: exposure and the cover test, whether the blast may fire, the rebuke. Host only.</summary>
    internal sealed class AnklagerJudgementService : IAnklagerJudgement
    {
        // The cover test's layers: Default 0, Room 8, InteractableObject 9, Colliders 11, Terrain 25, Vehicle 30. Vanilla's
        // collidersAndRoomMaskAndDefault (StartOfRound.cs: 1107298561 = 0, 8, 11, 25, 30) plus 9, where the interior doors'
        // solid box collider is (SteelDoorMapModel and FancyDoorMapModel prefabs). Players (3), enemies (19), ragdolls (20),
        // items (6), foliage (10), railings (28), line-of-sight helpers (18) and placement helpers (26, 27) are left out;
        // triggers are ignored.
        internal const int CoverMask = (1 << 0) | (1 << 8) | (1 << 9) | (1 << 11) | (1 << 25) | (1 << 30);

        /// <summary>A line is cast again past the rider's own vehicle at most this many times; then it counts as blocked.</summary>
        private const int MaxCoverPasses = 16;
        /// <summary>The next cast starts this far past a hit on the rider's own vehicle.</summary>
        private const float CoverStepMetres = 0.01f;

        /// <summary>The actors a blast struck lately; the round reset clears it.</summary>
        internal static AnklagerJudgementStrikes Strikes { get; } = new AnklagerJudgementStrikes();

        public float Exposure(AnklagerAI anklager, AnklagerActor actor)
        {
            if (anklager == null || anklager.HeadGlow == null || !AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out Vector3 centre, out Vector3 feet))
                return 0f;

            Vector3 origin = anklager.HeadGlow.position;
            Transform vehicle = OwnVehicle(AnklagerActors.Player(actor));
            int clear = (IsClear(origin, eyes, vehicle) ? 1 : 0) + (IsClear(origin, centre, vehicle) ? 1 : 0)
                + (IsClear(origin, feet + Vector3.up * AnklagerJudgementRules.FeetLiftMetres, vehicle) ? 1 : 0);
            return AnklagerJudgementRules.Exposure(clear);
        }

        public bool BlastReady(AnklagerAI anklager) => anklager != null && anklager.JudgementBlastReady;

        public bool CanBlast(AnklagerAI anklager, AnklagerActor actor)
        {
            if (anklager == null || !anklager.JudgementBlastReady || !AnklagerActors.IsPresent(actor) || !CanBeJudged(actor)
                || !AnklagerActors.TryGetPoints(actor, out _, out _, out Vector3 feet))
            {
                return false;
            }

            float range = Plugin.ModConfig.BlastRange.Value;
            float distance = Vector3.Distance(anklager.transform.position, feet);
            // The cheap checks come before the line casts.
            if (distance >= range * AnklagerJudgementRules.QuickReachShare)
                return false;

            float exposure = Exposure(anklager, actor);
            return exposure > 0f && AnklagerJudgementRules.CanQuickBlast(true, distance, range, AnklagerSeams.Watcher.CanSee(anklager, actor), exposure);
        }

        public bool TryRebuke(AnklagerAI anklager, AnklagerActor actor) => anklager != null && CanBeJudged(actor) && anklager.HostJudgementTryRebuke(actor);

        /// <summary>0.5 during the half-speed period after a blast, else 1.</summary>
        public float SpeedFactor(AnklagerAI anklager) => anklager != null ? anklager.JudgementSpeedFactor : 1f;

        /// <summary>A blast killed, removed or hurt the actor within the last 5 s.</summary>
        public bool StruckRecently(AnklagerActor actor) => Strikes.StruckRecently(actor, Time.timeAsDouble);

        /// <summary>Every player; an enemy only while it is spawned and a blast can kill, damage or remove it.</summary>
        public bool CanBeJudged(AnklagerActor actor)
        {
            return !actor.IsEnemy || CanBeJudged(AnklagerActors.Enemy(actor));
        }

        /// <summary>The enemy is spawned and a blast can kill, damage or remove it.</summary>
        internal static bool CanBeJudged(EnemyAI enemy)
        {
            return enemy != null && enemy.enemyType != null
                && AnklagerJudgementRules.CanBeJudged(enemy.enemyType.canDie, enemy.enemyType.canBeDestroyed, Removal(enemy), Plugin.ModConfig.RemoveUnkillableEnemies.Value);
        }

        /// <summary>
        /// What the port knows of the enemy's type. The audited types are named exactly, so a modded type built on
        /// them is not taken for them; any other type vanilla cannot destroy is unknown and cannot be removed.
        /// </summary>
        internal static AnklagerEnemyRemoval Removal(EnemyAI enemy)
        {
            if (enemy is CadaverGrowthAI)
                return AnklagerEnemyRemoval.Never;

            Type type = enemy.GetType();
            return type == typeof(DressGirlAI) || type == typeof(ButlerBeesEnemyAI) ? AnklagerEnemyRemoval.Audited : AnklagerEnemyRemoval.Vanilla;
        }

        /// <summary>The vehicle the player rides, whose own body never hides it; null for none and for an enemy.</summary>
        private static Transform OwnVehicle(PlayerControllerB player)
        {
            Transform parent = player == null ? null : player.overridePhysicsParent != null ? player.overridePhysicsParent : player.physicsParent;
            VehicleController vehicle = parent != null ? parent.GetComponentInParent<VehicleController>() : null;
            return vehicle != null ? vehicle.transform : null;
        }

        /// <summary>
        /// True when nothing on the cover mask lies on the line, the rider's own vehicle aside. Each cast reports the
        /// nearest hit; a hit on that vehicle is passed and the rest of the line cast again. A line that needs more
        /// casts than <see cref="MaxCoverPasses"/> counts as blocked, never as clear.
        /// </summary>
        private static bool IsClear(Vector3 from, Vector3 to, Transform ignoredVehicle)
        {
            Vector3 line = to - from;
            float length = line.magnitude;
            if (length < 0.001f)
                return true;

            Vector3 direction = line / length;
            float travelled = 0f;
            for (int pass = 0; pass < MaxCoverPasses; pass++)
            {
                if (!Physics.Raycast(from + direction * travelled, direction, out RaycastHit hit, length - travelled, CoverMask, QueryTriggerInteraction.Ignore))
                    return true;
                if (ignoredVehicle == null || !hit.collider.transform.IsChildOf(ignoredVehicle))
                    return false;

                travelled += hit.distance + CoverStepMetres;
                if (travelled >= length)
                    return true;
            }

            return false;
        }
    }
}
