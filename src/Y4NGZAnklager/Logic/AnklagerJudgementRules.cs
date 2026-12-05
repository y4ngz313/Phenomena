using System;
using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>How an Anklager answers a crime it saw.</summary>
    internal enum AnklagerReactionChoice : byte
    {
        None,
        /// <summary>A killing: turn, stare, approach.</summary>
        GraveWitness,
        /// <summary>Step between the aggressor and its victim and rebuke the aggressor.</summary>
        Protect,
        /// <summary>A first, minor injury: turn and stare.</summary>
        LightNotice,
    }

    /// <summary>What a blast does to an enemy it hits.</summary>
    internal enum AnklagerEnemyFate : byte
    {
        /// <summary>Nothing: the blast cannot remove it, so it is never judged.</summary>
        Spared,
        /// <summary>A hit by the damage formula, through the enemy's own hit code.</summary>
        Damaged,
        /// <summary>The vanilla kill.</summary>
        Killed,
        /// <summary>It cannot die, so it leaves the round.</summary>
        Removed,
    }

    /// <summary>What the port knows about how a type of enemy can leave the round.</summary>
    internal enum AnklagerEnemyRemoval : byte
    {
        /// <summary>Any type not named below: vanilla's kill or destroy path removes it, or nothing can.</summary>
        Vanilla,
        /// <summary>
        /// A type vanilla cannot destroy whose hold on the world outside itself was audited (the Ghost Girl, Butler
        /// Bees): the host takes that back and despawns it.
        /// </summary>
        Audited,
        /// <summary>A Cadaver Growth: what it holds on every machine cannot be taken back mid-round, so it never leaves.</summary>
        Never,
    }

    /// <summary>The rules of the reactions, the cover test and the blast.</summary>
    internal static class AnklagerJudgementRules
    {
        /// <summary>The three lines of the cover test: to the eyes, the centre and the feet.</summary>
        internal const int CoverLines = 3;
        /// <summary>The feet line ends this high above the feet (12 of the original's units).</summary>
        internal const float FeetLiftMetres = 0.2286f;
        /// <summary>The quick blast fires within this share of the blast's range.</summary>
        internal const float QuickReachShare = 0.85f;
        /// <summary>The flash reaches this share of the blast's range.</summary>
        internal const float FlashReachShare = 1.15f;
        /// <summary>
        /// One enemy hit point stands for this much of the original's damage: the scale of
        /// <c>[Judgement] ProvokeHitPoints</c>, where 6 hit points are 375 damage.
        /// </summary>
        internal const float HitPointDamage = 375f / 6f;
        /// <summary>Damage never exceeds this many times <c>[Judgement] BlastDamage</c>.</summary>
        internal const float MaxDamageFactor = 4f;
        /// <summary>
        /// Guilt slows a player once its intensity passes 0.25: by up to 30 % at full intensity
        /// (1 − 0.3 × (intensity − 0.25) / 0.75).
        /// </summary>
        internal const float GuiltSlowFrom = 0.25f;
        internal const float GuiltSlowMost = 0.3f;
        /// <summary>A movement factor changes in steps of this size, so a slowly changing guilt rewrites the speed rarely.</summary>
        internal const float MovementFactorStep = 0.01f;

        private const float FullFalloffShare = 0.3f;
        private const float FalloffSpanShare = 0.7f;
        private const float MinFalloff = 0.35f;
        private const float FlashFacingBase = 0.35f;
        private const float DamageExposureBase = 0.4f;

        private static readonly float[] StageGlows = { 0f, 0.08f, 0.32f, 0.55f, 0.7f };

        /// <summary>
        /// The reaction to one crime this Anklager perceived. Only a crime it saw itself counts; one it heard and
        /// later confirmed, or sensed, only adds guilt. Nothing is queued while it judges or fires
        /// (<paramref name="busy"/>). A killing calls the full witness reaction. An injury calls protection when it
        /// was serious, repeated, against a favoured victim, or by an offender already Angry here, and the
        /// aggressor's protect cooldown is over; otherwise the light notice, unless a witness reaction is queued
        /// already.
        /// </summary>
        /// <param name="seen">The Anklager saw the crime itself.</param>
        /// <param name="repeat">The offender committed another crime shortly before.</param>
        /// <param name="victimFavored">The victim is liked or cherished.</param>
        internal static AnklagerReactionChoice ChooseReaction(AnklagerCrimeKind kind, bool seen, bool repeat, bool victimFavored,
            bool busy, bool witnessQueued, bool protectReady, AnklagerStage offenderStage, bool victimPresent)
        {
            if (!seen || busy)
                return AnklagerReactionChoice.None;
            if (kind == AnklagerCrimeKind.Murder)
                return AnklagerReactionChoice.GraveWitness;
            if (!protectReady)
                return AnklagerReactionChoice.None;

            bool protect = victimFavored || kind == AnklagerCrimeKind.SeriousInjury || repeat || offenderStage >= AnklagerStage.Angry;
            if (protect && victimPresent)
                return AnklagerReactionChoice.Protect;

            return witnessQueued ? AnklagerReactionChoice.None : AnklagerReactionChoice.LightNotice;
        }

        /// <summary>A state in which a perceived crime queues no reaction.</summary>
        internal static bool IsBusy(AnklagerState state) => state == AnklagerState.Judging || state == AnklagerState.Attacking;

        /// <summary>The glow a stage shows: 0, 0.08, 0.32, 0.55, 0.7.</summary>
        internal static float StageGlow(AnklagerStage stage)
        {
            int index = (int)stage;
            return index < StageGlows.Length ? StageGlows[index] : StageGlows[StageGlows.Length - 1];
        }

        /// <summary>0 to 1: the share of the cover test's lines nothing blocked.</summary>
        internal static float Exposure(int clearLines)
        {
            return Math.Min(CoverLines, Math.Max(0, clearLines)) / (float)CoverLines;
        }

        /// <summary>The quick blast fires: off cooldown, the target closer than 0.85 of the range, in sight and at least partly exposed.</summary>
        internal static bool CanQuickBlast(bool blastReady, float distanceMetres, float rangeMetres, bool seen, float exposure)
        {
            return blastReady && distanceMetres < rangeMetres * QuickReachShare && seen && exposure > 0f;
        }

        /// <summary>
        /// The blast hurts an actor that is its target or known guilty here, within the range of the head and at
        /// least partly exposed. Everyone else only sees the flash.
        /// </summary>
        internal static bool IsHit(bool isTarget, bool knownGuilty, float distanceMetres, float rangeMetres, float exposure)
        {
            return (isTarget || knownGuilty) && distanceMetres <= rangeMetres && exposure > 0f;
        }

        /// <summary>1 within 0.3 of the range, falling to 0.35 at the range and beyond.</summary>
        internal static float Falloff(float distanceMetres, float rangeMetres)
        {
            if (rangeMetres <= 0f)
                return MinFalloff;

            float fall = 1f - (distanceMetres - rangeMetres * FullFalloffShare) / (rangeMetres * FalloffSpanShare);
            return Math.Min(1f, Math.Max(MinFalloff, fall));
        }

        /// <summary>
        /// The flash one living player gets: 0 beyond 1.15 of the range or in full cover, else
        /// (0.35 + 0.65 facing) x falloff x exposure x the blast's factor, at most 1.
        /// </summary>
        /// <param name="facing">The dot product of the player's view and the direction to the head.</param>
        internal static float FlashStrength(float facing, float distanceMetres, float rangeMetres, float exposure, float flashFactor)
        {
            if (exposure <= 0f || distanceMetres > rangeMetres * FlashReachShare)
                return 0f;

            float strength = (FlashFacingBase + (1f - FlashFacingBase) * Math.Max(0f, facing))
                * Falloff(distanceMetres, rangeMetres) * Math.Min(1f, exposure) * flashFactor;
            return Math.Min(1f, Math.Max(0f, strength));
        }

        /// <summary>
        /// The damage of a blast hit when one hit no longer kills: base x multiplier x falloff x
        /// (0.4 + 0.6 exposure), at most 4 x base.
        /// </summary>
        internal static float Damage(float baseDamage, float multiplier, float distanceMetres, float rangeMetres, float exposure)
        {
            float damage = baseDamage * multiplier * Falloff(distanceMetres, rangeMetres)
                * (DamageExposureBase + (1f - DamageExposureBase) * Math.Min(1f, Math.Max(0f, exposure)));
            return Math.Max(0f, Math.Min(damage, baseDamage * MaxDamageFactor));
        }

        /// <summary>A player's health lost, rounded.</summary>
        internal static int PlayerDamage(float damage) => Math.Max(0, (int)Math.Round(damage));

        /// <summary>An enemy's hit force: at least 1 for any damage, 0 for none.</summary>
        internal static int EnemyForce(float damage)
        {
            return damage <= 0f ? 0 : Math.Max(1, (int)Math.Round(damage / HitPointDamage));
        }

        /// <summary>
        /// What a blast does to an enemy: one that can die is killed or damaged; one that cannot is removed while
        /// <paramref name="removeUnkillable"/> is on and vanilla can destroy it or its type was audited. Anything
        /// else is spared, a Cadaver Growth always.
        /// </summary>
        internal static AnklagerEnemyFate EnemyFate(bool oneHitKill, bool canDie, bool canBeDestroyed, AnklagerEnemyRemoval removal, bool removeUnkillable)
        {
            if (removal == AnklagerEnemyRemoval.Never)
                return AnklagerEnemyFate.Spared;
            if (canDie)
                return oneHitKill ? AnklagerEnemyFate.Killed : AnklagerEnemyFate.Damaged;
            if (!removeUnkillable)
                return AnklagerEnemyFate.Spared;

            return canBeDestroyed || removal == AnklagerEnemyRemoval.Audited ? AnklagerEnemyFate.Removed : AnklagerEnemyFate.Spared;
        }

        /// <summary>
        /// An enemy can be judged only when a blast can kill, damage or remove it: one it would spare never becomes
        /// an offender, a target or the subject of a rebuke or a blast.
        /// </summary>
        internal static bool CanBeJudged(bool canDie, bool canBeDestroyed, AnklagerEnemyRemoval removal, bool removeUnkillable)
        {
            return EnemyFate(true, canDie, canBeDestroyed, removal, removeUnkillable) != AnklagerEnemyFate.Spared;
        }

        /// <summary>1 up to an intensity of 0.25, then down to 0.7 at intensity 1; an intensity that is not a finite number reads as 0.</summary>
        internal static float GuiltSpeedFactor(float guiltIntensity)
        {
            if (!IsFinite(guiltIntensity))
                return 1f;

            float over = Math.Max(0f, Math.Min(1f, guiltIntensity) - GuiltSlowFrom);
            return 1f - GuiltSlowMost * over / (1f - GuiltSlowFrom);
        }

        /// <summary>
        /// The factor on a player's walking speed: the lower of the rebuke's slow (while it runs) and the guilt's,
        /// in steps of 0.01, between 0 and 1. A rebuke factor that is not a finite number is ignored, so the result
        /// is always a finite number.
        /// </summary>
        internal static float MovementFactor(bool rebukeSlowing, float rebukeFactor, float guiltIntensity)
        {
            float factor = GuiltSpeedFactor(guiltIntensity);
            if (rebukeSlowing && IsFinite(rebukeFactor))
                factor = Math.Min(factor, rebukeFactor);
            factor = (float)Math.Round(factor / MovementFactorStep) * MovementFactorStep;
            return Math.Min(1f, Math.Max(0f, factor));
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>One Anklager's cooldowns and its half-speed period, on the host, against the server clock.</summary>
    internal sealed class AnklagerJudgementClock
    {
        internal const float RebukeCooldownSeconds = 8f;
        internal const float HalfSpeed = 0.5f;
        /// <summary>A new Anklager cannot fire for this long (init.lua:66).</summary>
        internal const float SpawnBlastCooldownSeconds = 5f;

        private readonly Dictionary<AnklagerActor, double> _protectReadyAt = new Dictionary<AnklagerActor, double>();
        private readonly List<AnklagerActor> _expired = new List<AnklagerActor>();
        private double _blastReadyAt;
        private double _rebukeReadyAt;
        private double _fullSpeedAt;

        internal bool BlastReady(double now) => now >= _blastReadyAt;

        /// <summary>The Anklager has just spawned: its first blast waits <see cref="SpawnBlastCooldownSeconds"/>.</summary>
        internal void StartSpawnCooldown(double now)
        {
            _blastReadyAt = now + SpawnBlastCooldownSeconds;
        }

        /// <summary>The release clip of a blast ended, or its charge stopped: the next blast waits the blast's cooldown.</summary>
        internal void StartBlastCooldown(double now, in AnklagerBlastTimes times)
        {
            _blastReadyAt = now + times.CooldownSeconds;
        }

        /// <summary>The blast's recovery ended: the Anklager moves at half speed for the blast's slowed period.</summary>
        internal void StartSlowedPeriod(double now, in AnklagerBlastTimes times)
        {
            _fullSpeedAt = now + times.SlowedSeconds;
        }

        /// <summary>0.5 during the half-speed period after a blast, else 1.</summary>
        internal float SpeedFactor(double now) => now < _fullSpeedAt ? HalfSpeed : 1f;

        /// <summary>True, and the cooldown starts, when the rebuke is off cooldown.</summary>
        internal bool TryStartRebuke(double now)
        {
            if (now < _rebukeReadyAt)
                return false;

            _rebukeReadyAt = now + RebukeCooldownSeconds;
            return true;
        }

        internal bool ProtectReady(AnklagerActor aggressor, double now)
        {
            return !_protectReadyAt.TryGetValue(aggressor, out double readyAt) || now >= readyAt;
        }

        /// <summary>A protect reaction against the aggressor was queued; the next waits its cooldown.</summary>
        internal void StartProtectCooldown(AnklagerActor aggressor, double now)
        {
            foreach (KeyValuePair<AnklagerActor, double> entry in _protectReadyAt)
            {
                if (now >= entry.Value)
                    _expired.Add(entry.Key);
            }

            for (int i = 0; i < _expired.Count; i++)
                _protectReadyAt.Remove(_expired[i]);
            _expired.Clear();
            _protectReadyAt[aggressor] = now + AnklagerProtectSequence.CooldownSeconds;
        }
    }

    /// <summary>
    /// Which actors a blast struck lately, on the host, and which Anklager struck them: a death soon after is the
    /// Anklager's, not a player's. An Anklager that leaves takes its strikes along.
    /// </summary>
    internal sealed class AnklagerJudgementStrikes
    {
        internal const float RecentSeconds = 5f;

        private struct Strike
        {
            internal double At;
            internal ulong Striker;
        }

        private readonly Dictionary<AnklagerActor, Strike> _struck = new Dictionary<AnklagerActor, Strike>();
        private readonly List<AnklagerActor> _dropped = new List<AnklagerActor>();

        /// <summary>The Anklager <paramref name="striker"/> killed, removed or damaged the actor now.</summary>
        internal void Record(AnklagerActor actor, ulong striker, double now)
        {
            foreach (KeyValuePair<AnklagerActor, Strike> entry in _struck)
            {
                if (now - entry.Value.At >= RecentSeconds)
                    _dropped.Add(entry.Key);
            }

            Drop();
            _struck[actor] = new Strike { At = now, Striker = striker };
        }

        /// <summary>True for 5 s after a blast struck the actor, while the Anklager that struck it is still there.</summary>
        internal bool StruckRecently(AnklagerActor actor, double now)
        {
            return _struck.TryGetValue(actor, out Strike strike) && now - strike.At < RecentSeconds;
        }

        /// <summary>The Anklager <paramref name="striker"/> is gone: its strikes no longer count.</summary>
        internal void Forget(ulong striker)
        {
            foreach (KeyValuePair<AnklagerActor, Strike> entry in _struck)
            {
                if (entry.Value.Striker == striker)
                    _dropped.Add(entry.Key);
            }

            Drop();
        }

        internal void Clear() => _struck.Clear();

        private void Drop()
        {
            for (int i = 0; i < _dropped.Count; i++)
                _struck.Remove(_dropped[i]);
            _dropped.Clear();
        }
    }
}
