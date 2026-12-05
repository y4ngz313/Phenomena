using System;
using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>The host's favor settings as the config gives them now.</summary>
    internal struct AnklagerFavorSettings
    {
        internal bool Enabled;
        /// <summary>Points at which a player is liked; cherished at twice this. Read as at least 1.</summary>
        internal float Threshold;
        /// <summary>Points for stopping a wrongdoer or saving someone; any other monster kill earns a third.</summary>
        internal float Deed;
        internal float PassivePerMinute;
        internal bool HealEnabled;
        internal int HealAmount;
        /// <summary>Seconds between heals of a liked player; a cherished one waits <see cref="AnklagerFavorLedger.CherishedCooldownFactor"/> of it.</summary>
        internal float HealCooldownSeconds;
        /// <summary>What a crime against a liked player is multiplied by; a cherished one by <see cref="AnklagerFavorLedger.CherishedProtectFactor"/> times this.</summary>
        internal float ProtectMultiplier;
    }

    /// <summary>A player's tier before and after a change of points.</summary>
    internal readonly struct AnklagerFavorChange
    {
        internal readonly AnklagerActor Actor;
        internal readonly AnklagerFavorTier Old;
        internal readonly AnklagerFavorTier New;

        internal AnklagerFavorChange(AnklagerActor actor, AnklagerFavorTier old, AnklagerFavorTier now)
        {
            Actor = actor;
            Old = old;
            New = now;
        }

        internal bool Rose => New > Old;

        /// <summary>
        /// The chat line for the change: likes or cherishes on a rise, no longer favors on a fall to neutral. A fall
        /// from cherished to liked and no change say nothing.
        /// </summary>
        internal string Line(string name)
        {
            if (name == null)
                return null;
            if (New > Old)
                return New == AnklagerFavorTier.Liked ? AnklagerChatLines.Likes(name) : AnklagerChatLines.Cherishes(name);
            return New < Old && New == AnklagerFavorTier.Neutral ? AnklagerChatLines.NoLongerFavors(name) : null;
        }
    }

    /// <summary>
    /// How much the Anklager likes each player: 0 to three times the threshold, no decay. Liked at the threshold,
    /// cherished at twice it. Good deeds and clean conduct in its sight add points; any crime costs some, a murder
    /// all of them. It also keeps each player's heal and chat clocks and the three intervals of the host's favor
    /// tick. Host only; it lives for one round.
    /// </summary>
    internal sealed class AnklagerFavorLedger
    {
        internal const float InjuryLoss = 15f;
        internal const float SeriousInjuryLoss = 30f;
        internal const float CherishedProtectFactor = 1.25f;
        internal const float CherishedCooldownFactor = 0.6f;
        /// <summary>Seconds without a crime before clean conduct earns points.</summary>
        internal const float CleanSeconds = 120f;
        internal const float ConductIntervalSeconds = 10f;
        /// <summary>The passive gain per minute is earned in this many steps.</summary>
        internal const float ConductStepsPerMinute = 6f;
        internal const float HealIntervalSeconds = 2f;
        internal const float HealChance = 0.35f;
        /// <summary>1600 units: the furthest a healer stands from the player, feet to feet.</summary>
        internal const float HealRangeMetres = 30.48f;
        /// <summary>A player's full health: vanilla clamps health to it.</summary>
        internal const int FullHealth = 100;
        /// <summary>Vanilla ends the critical state when health climbs back to this.</summary>
        internal const int CriticalRecoveryHealth = 20;

        private readonly Dictionary<AnklagerActor, Record> _records = new Dictionary<AnklagerActor, Record>();
        private double _nextConduct = double.NaN;
        private double _nextHeal = double.NaN;
        private double _nextRemind = double.NaN;
        /// <summary>The last heal request number; it never restarts, so an answer from an earlier round matches nothing.</summary>
        private int _lastRequest;

        internal AnklagerFavorSettings Settings;

        private float Threshold => Math.Max(Settings.Threshold, 1f);

        /// <summary>Neutral for anyone with favor off, for an enemy and for a player without a record.</summary>
        internal AnklagerFavorTier Tier(AnklagerActor actor)
        {
            return Settings.Enabled && _records.TryGetValue(actor, out Record record) ? record.Tier : AnklagerFavorTier.Neutral;
        }

        internal float Points(AnklagerActor actor) => _records.TryGetValue(actor, out Record record) ? record.Points : 0f;

        /// <summary>1 for a neutral victim, the multiplier for a liked one and 1.25 times it for a cherished one.</summary>
        internal float ProtectMultiplier(AnklagerActor victim)
        {
            switch (Tier(victim))
            {
                case AnklagerFavorTier.Liked:
                    return Settings.ProtectMultiplier;
                case AnklagerFavorTier.Cherished:
                    return Settings.ProtectMultiplier * CherishedProtectFactor;
                default:
                    return 1f;
            }
        }

        /// <summary>Adds points to a player, kept between 0 and three times the threshold. Nothing changes with favor off.</summary>
        internal AnklagerFavorChange Add(AnklagerActor actor, float points)
        {
            if (!Settings.Enabled || !actor.IsPlayer || points == 0f)
                return default;

            Record record = Get(actor);
            record.Points = Math.Min(Math.Max(record.Points + points, 0f), Threshold * 3f);
            return Retier(actor, record);
        }

        /// <summary>
        /// A crime by <paramref name="offender"/>, seen or not: an injury costs 15 points, a serious injury 30, a
        /// murder all of them, and clean conduct starts again from <paramref name="now"/>. Only a player has favor.
        /// It counts with favor off too, so switching favor on again restores nothing a crime took.
        /// </summary>
        internal AnklagerFavorChange Crime(AnklagerActor offender, AnklagerCrimeKind kind, double now)
        {
            if (!offender.IsPlayer)
                return default;

            Record record = Get(offender);
            record.CleanSince = now;
            if (record.Points <= 0f)
                return default;

            float loss = kind == AnklagerCrimeKind.Murder ? record.Points : kind == AnklagerCrimeKind.SeriousInjury ? SeriousInjuryLoss : InjuryLoss;
            record.Points = Math.Max(0f, record.Points - loss);
            return Retier(offender, record);
        }

        /// <summary>A crime against <paramref name="victim"/> may be called out: it is liked and nobody called out a crime against it for 12 s.</summary>
        internal bool OutrageDue(AnklagerActor victim, double now)
        {
            return Tier(victim) != AnklagerFavorTier.Neutral && now >= _records[victim].NextOutrage;
        }

        internal void NoteOutrage(AnklagerActor victim, double now)
        {
            if (_records.TryGetValue(victim, out Record record))
                record.NextOutrage = now + AnklagerChatLines.DaresToHarmCooldownSeconds;
        }

        /// <summary>The points one conduct step adds: a sixth of the passive gain per minute.</summary>
        internal float ConductGain => Settings.PassivePerMinute / ConductStepsPerMinute;

        /// <summary>The player committed no crime for <see cref="CleanSeconds"/>; a player without a record never did.</summary>
        internal bool ConductDue(AnklagerActor actor, double now)
        {
            return Settings.Enabled && actor.IsPlayer && now - Get(actor).CleanSince >= CleanSeconds;
        }

        /// <summary>
        /// One clean-conduct step for a player: it gains <see cref="ConductGain"/> when it is alive, Peaceful in the
        /// ledger of everything, clean for <see cref="CleanSeconds"/> and perceived by an Anklager. Sight is asked
        /// last, only of a player that passed every other gate.
        /// </summary>
        internal AnklagerFavorChange Conduct<TSight>(AnklagerActor player, bool alive, AnklagerStage stage, double now, ref TSight sight)
            where TSight : struct, IAnklagerFavorSight
        {
            if (ConductGain <= 0f || !alive || stage != AnklagerStage.Peaceful || !ConductDue(player, now) || !sight.Perceives(player))
                return default;

            return Add(player, ConductGain);
        }

        /// <summary>Healing is on, the player is liked or cherished and its heal cooldown has run out.</summary>
        internal bool HealDue(AnklagerActor actor, double now)
        {
            return Settings.HealEnabled && Tier(actor) != AnklagerFavorTier.Neutral && now >= _records[actor].NextHeal;
        }

        /// <summary>A roll from 0 to 1 heals below <see cref="HealChance"/>.</summary>
        internal static bool RollsHeal(double roll) => roll < HealChance;

        /// <summary>Health a heal of <paramref name="amount"/> restores to a player at <paramref name="health"/>: never above full health, never negative.</summary>
        internal static int HealedAmount(int health, int amount) => Math.Max(0, Math.Min(amount, FullHealth - health));

        /// <summary>
        /// The index of the healer: the nearest candidate within <see cref="HealRangeMetres"/> that sees the player;
        /// -1 for none. Sight is asked only of a candidate in range and nearer than the best so far.
        /// </summary>
        internal static int NearestHealer<T>(ref T candidates) where T : struct, IAnklagerHealerCandidates
        {
            int best = -1;
            float bestDistance = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                float distance = candidates.Distance(i);
                if (distance <= HealRangeMetres && (best < 0 || distance < bestDistance) && candidates.Sees(i))
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return best;
        }

        /// <summary>The heal cooldown of a tier: the setting for liked, 60 % of it for cherished.</summary>
        internal float HealCooldown(AnklagerFavorTier tier)
        {
            return tier == AnklagerFavorTier.Cherished ? Settings.HealCooldownSeconds * CherishedCooldownFactor : Settings.HealCooldownSeconds;
        }

        /// <summary>
        /// A heal was sent: the player's cooldown for its tier starts now, and the returned request number, never 0,
        /// is the one answer the host accepts for it.
        /// </summary>
        internal int StartHeal(AnklagerActor actor, double now)
        {
            if (!_records.TryGetValue(actor, out Record record))
                return 0;

            record.NextHeal = now + HealCooldown(record.Tier);
            _lastRequest = _lastRequest == int.MaxValue ? 1 : _lastRequest + 1;
            record.PendingHeal = _lastRequest;
            return _lastRequest;
        }

        /// <summary>
        /// True once for the answer to the player's open heal request; false for any other number, a repeat, and a
        /// player whose record went because it left.
        /// </summary>
        internal bool TakeHealAnswer(AnklagerActor actor, int request)
        {
            if (request == 0 || !_records.TryGetValue(actor, out Record record) || record.PendingHeal != request)
                return false;

            record.PendingHeal = 0;
            return true;
        }

        /// <summary>The heal restored nothing: the player may be healed again at the next chance.</summary>
        internal void CancelHealCooldown(AnklagerActor actor)
        {
            if (_records.TryGetValue(actor, out Record record))
                record.NextHeal = 0d;
        }

        /// <summary>True, and the clock restarts, when the mends line for this player was last sent 45 s ago or never.</summary>
        internal bool TakeMendsLine(AnklagerActor actor, double now)
        {
            if (!_records.TryGetValue(actor, out Record record) || now < record.NextMends)
                return false;

            record.NextMends = now + AnklagerChatLines.MendsCooldownSeconds;
            return true;
        }

        /// <summary>Every liked or cherished player, into <paramref name="liked"/> after clearing it.</summary>
        internal void Liked(List<AnklagerActor> liked)
        {
            liked.Clear();
            if (!Settings.Enabled)
                return;

            foreach (KeyValuePair<AnklagerActor, Record> pair in _records)
            {
                if (pair.Value.Tier != AnklagerFavorTier.Neutral)
                    liked.Add(pair.Key);
            }
        }

        /// <summary>Every player whose tier no longer matches its points, after a change of threshold, into <paramref name="changes"/> after clearing it.</summary>
        internal void Retier(List<AnklagerFavorChange> changes)
        {
            changes.Clear();
            if (!Settings.Enabled)
                return;

            foreach (KeyValuePair<AnklagerActor, Record> pair in _records)
            {
                AnklagerFavorTier tier = TierFor(pair.Value.Points);
                if (tier == pair.Value.Tier)
                    continue;

                changes.Add(new AnklagerFavorChange(pair.Key, pair.Value.Tier, tier));
                pair.Value.Tier = tier;
            }
        }

        /// <summary>Clean conduct is due every 10 s; the first call starts the clock.</summary>
        internal bool ConductTick(double now) => Due(ref _nextConduct, now, ConductIntervalSeconds);

        /// <summary>A heal chance is due every 2 s; the first call starts the clock.</summary>
        internal bool HealTick(double now) => Due(ref _nextHeal, now, HealIntervalSeconds);

        /// <summary>The watches-over line is due every 300 s; the first call starts the clock.</summary>
        internal bool RemindTick(double now) => Due(ref _nextRemind, now, AnklagerChatLines.WatchesOverIntervalSeconds);

        /// <summary>A player who left: a later player in the slot starts clean.</summary>
        internal void Forget(AnklagerActor actor) => _records.Remove(actor);

        /// <summary>Round end: every record and every clock goes.</summary>
        internal void Clear()
        {
            _records.Clear();
            _nextConduct = _nextHeal = _nextRemind = double.NaN;
        }

        private static bool Due(ref double next, double now, float interval)
        {
            if (double.IsNaN(next))
            {
                next = now + interval;
                return false;
            }

            if (now < next)
                return false;

            next = now + interval;
            return true;
        }

        private AnklagerFavorTier TierFor(float points)
        {
            return points >= Threshold * 2f ? AnklagerFavorTier.Cherished : points >= Threshold ? AnklagerFavorTier.Liked : AnklagerFavorTier.Neutral;
        }

        private AnklagerFavorChange Retier(AnklagerActor actor, Record record)
        {
            AnklagerFavorTier old = record.Tier;
            record.Tier = TierFor(record.Points);
            return new AnklagerFavorChange(actor, old, record.Tier);
        }

        private Record Get(AnklagerActor actor)
        {
            if (!_records.TryGetValue(actor, out Record record))
            {
                record = new Record();
                _records.Add(actor, record);
            }

            return record;
        }

        private sealed class Record
        {
            internal float Points;
            internal AnklagerFavorTier Tier;
            /// <summary>A player without a crime is clean from the start.</summary>
            internal double CleanSince = double.NegativeInfinity;
            internal double NextHeal;
            internal double NextMends;
            internal double NextOutrage;
            /// <summary>The heal request awaiting its answer; 0 for none.</summary>
            internal int PendingHeal;
        }
    }
}
