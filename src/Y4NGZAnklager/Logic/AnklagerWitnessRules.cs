using System;

namespace Y4NGZAnklager
{
    /// <summary>A point in the world as the pure witness rules carry it; the plugin converts it to and from a Vector3.</summary>
    internal readonly struct AnklagerWitnessPoint
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;

        internal AnklagerWitnessPoint(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>What one Anklager's senses caught of a crime at the moment it happened.</summary>
    internal enum AnklagerWitnessSense : byte
    {
        None,
        /// <summary>Close enough to hear it: it counts once the culprit is seen near the scene.</summary>
        Heard,
        /// <summary>Supernatural sensing: within its radius, unseen.</summary>
        Sensed,
        Seen,
    }

    /// <summary>What the host made of one harm report: a crime, or the rule that made it none.</summary>
    internal enum AnklagerHarmVerdict : byte
    {
        /// <summary>A crime: a murder now, or an injury that becomes one once the hits of 0.6 s are added up.</summary>
        Crime,
        /// <summary>A client reported harm to a player its machine does not run.</summary>
        SenderNotOwner,
        /// <summary>No Anklager is registered.</summary>
        NoWatcher,
        /// <summary>The report names no victim, or a slot without a player.</summary>
        UnknownVictim,
        /// <summary>The injured victim is no longer present.</summary>
        VictimGone,
        /// <summary>Nobody is named, and for a death nobody hurt the victim within 6 s before.</summary>
        NoAttacker,
        SelfHarm,
        /// <summary>A death by the Anklager's own blast.</summary>
        Judged,
        /// <summary>The victim is neither crew the Anklager protects nor a creature on the harmless list.</summary>
        NotProtected,
        /// <summary>The victim attacked the attacker within 20 s.</summary>
        SelfDefence,
        /// <summary>The victim is a harmless creature that attacked a crew member within 20 s.</summary>
        StoppedAttacker,
        /// <summary>The victim stood at Angry or higher in the ledger of everything at the attacker's first hit.</summary>
        VictimGuilty,
        /// <summary>The attacker is a monster the Anklager does not judge.</summary>
        NotJudged,
        /// <summary>The attacker is a dead player, forgiven.</summary>
        AttackerDead,
    }

    /// <summary>The witness settings as the ledger reads them: the config's values with the preset applied.</summary>
    internal struct AnklagerWitnessSettings
    {
        internal float ScoreInjury;
        internal float ScoreSeriousInjury;
        internal float ScoreMurder;
        internal float ThresholdSuspicious;
        internal float ThresholdAngry;
        internal float ThresholdFurious;
        internal float ThresholdJudgement;
        /// <summary>Injury and provocation guilt lost per minute; kill guilt loses half of it once remembered long enough.</summary>
        internal float DecayPerMinute;
        internal float MurderMemorySeconds;
        internal bool ForgiveOnDeath;
        /// <summary>0 to 1: the share of kill guilt that survives forgiveness.</summary>
        internal float AngerAfterDeath;
        internal float MonsterMultiplier;
        internal bool ProtectCrew;
        internal bool JudgeMonsters;
        internal float WitnessDistance;
        internal bool Supernatural;
        internal float SupernaturalRadius;
        internal bool JudgementOnProvoke;
        internal float ProvokeHitPoints;
    }

    /// <summary>The original's fixed numbers and the rules that need nothing but numbers.</summary>
    internal static class AnklagerWitnessRules
    {
        /// <summary>Harm one attacker does to one victim within this time counts as one injury.</summary>
        internal const float AggregationSeconds = 0.6f;
        /// <summary>A serious injury takes at least this share of the victim's full health.</summary>
        internal const float SeriousShare = 0.4f;
        /// <summary>A player's serious injury is also at least this much health.</summary>
        internal const float SeriousPlayerFloor = 35f;
        internal const float RepeatSeconds = 45f;
        internal const float RepeatMultiplier = 1.25f;
        internal const float RebukeSeconds = 12f;
        internal const float RebukeBonus = 10f;
        /// <summary>Injury guilt above this many judgement thresholds is cut.</summary>
        internal const float SoftCapThresholds = 2.5f;
        /// <summary>A Suspicious threshold of 0 still needs some guilt.</summary>
        internal const float SuspiciousMinimum = 0.01f;
        internal const float MurderDecayShare = 0.5f;
        internal const float ProvokeCountDecayShare = 0.5f;
        /// <summary>A victim that attacked its offender this recently defended itself against the reply.</summary>
        internal const float SelfDefenceSeconds = 20f;
        internal const float InnocenceSnapshotSeconds = 45f;
        /// <summary>A death nobody caused goes to whoever hurt the victim this recently.</summary>
        internal const float LastAttackerSeconds = 6f;
        /// <summary>A killer the enemy's owner named counts for a death that follows within this time.</summary>
        internal const float KillerSeconds = 2f;
        internal const float HeardSeconds = 40f;
        /// <summary>Crimes within this share of the witness distance are heard.</summary>
        internal const float HeardDistanceShare = 0.6f;
        internal const float HeardWeight = 0.75f;
        internal const float SensedWeight = 0.6f;
        /// <summary>A heard crime counts once its culprit is seen this close to the scene.</summary>
        internal static readonly float HeardConfirmMetres = AnklagerUnits.Metres(900f);
        /// <summary>Seeing the scene counts as seeing the crime while the offender stands this close to it.</summary>
        internal static readonly float SceneReachMetres = AnklagerUnits.Metres(1500f);
        /// <summary>
        /// Guilt for one hit point on the Anklager: the original's 25 % of its health is six hit points here, a shovel
        /// hit being one.
        /// </summary>
        internal const float GuiltPerHitPoint = 25f / 6f;
        /// <summary>How often the ledger decays and the heard crimes are checked.</summary>
        internal const float TickSeconds = 0.25f;

        internal static AnklagerStage StageFor(float score, in AnklagerWitnessSettings settings)
        {
            if (score >= settings.ThresholdJudgement)
                return AnklagerStage.FinalJudgement;
            if (score >= settings.ThresholdFurious)
                return AnklagerStage.Furious;
            if (score >= settings.ThresholdAngry)
                return AnklagerStage.Angry;
            return score >= Math.Max(settings.ThresholdSuspicious, SuspiciousMinimum) ? AnklagerStage.Suspicious : AnklagerStage.Peaceful;
        }

        /// <summary>
        /// The damage at which an injury is serious. A player's is health (40 of 100); a creature's is hit force
        /// against its hit points, where the player's floor of 35 has no meaning.
        /// </summary>
        internal static float SeriousDamage(bool victimIsPlayer, float fullHealth)
        {
            float share = SeriousShare * fullHealth;
            return victimIsPlayer ? Math.Max(SeriousPlayerFloor, share) : share;
        }

        internal static float SoftCap(in AnklagerWitnessSettings settings) => Math.Max(settings.ThresholdJudgement, 1f) * SoftCapThresholds;

        /// <summary>
        /// What an Anklager caught of a crime: it saw it; else it sensed it within the supernatural radius; else it
        /// heard it within <see cref="HeardDistanceShare"/> of the witness distance.
        /// </summary>
        internal static AnklagerWitnessSense Perceive(bool seen, float distanceToScene, in AnklagerWitnessSettings settings)
        {
            if (seen)
                return AnklagerWitnessSense.Seen;
            if (settings.Supernatural && distanceToScene <= settings.SupernaturalRadius)
                return AnklagerWitnessSense.Sensed;
            return distanceToScene <= settings.WitnessDistance * HeardDistanceShare ? AnklagerWitnessSense.Heard : AnklagerWitnessSense.None;
        }

        /// <summary>
        /// Whether the host takes a client's word that <paramref name="killer"/>'s hit killed an enemy. A client may
        /// always name its own player, also when the enemy's ownership moved away from it meanwhile; the enemy's
        /// owner may name any player, as it ran the hit that killed it.
        /// </summary>
        internal static bool AcceptsKiller(AnklagerActor killer, bool senderIsKiller, bool senderOwnsVictim)
        {
            return killer.IsPlayer && (senderIsKiller || senderOwnsVictim);
        }

        /// <summary>The debug line for a harm report that is no crime.</summary>
        internal static string NoCrimeLine(AnklagerActor attacker, AnklagerActor victim, bool killed, AnklagerHarmVerdict verdict)
        {
            return (killed ? "Death" : "Injury") + " of " + victim + " by " + attacker + " is no crime: " + Reason(verdict) + ".";
        }

        internal static string Reason(AnklagerHarmVerdict verdict)
        {
            switch (verdict)
            {
                case AnklagerHarmVerdict.SenderNotOwner:
                    return "the sending machine does not run the victim";
                case AnklagerHarmVerdict.NoWatcher:
                    return "no Anklager is registered";
                case AnklagerHarmVerdict.UnknownVictim:
                    return "unknown victim";
                case AnklagerHarmVerdict.VictimGone:
                    return "the victim is no longer present";
                case AnklagerHarmVerdict.NoAttacker:
                    return "no attacker";
                case AnklagerHarmVerdict.SelfHarm:
                    return "self-harm";
                case AnklagerHarmVerdict.Judged:
                    return "a death by the Anklager's blast";
                case AnklagerHarmVerdict.NotProtected:
                    return "the victim is not innocent: neither protected crew nor a harmless creature";
                case AnklagerHarmVerdict.SelfDefence:
                    return "the victim is not innocent: it attacked the attacker within " + SelfDefenceSeconds + " s";
                case AnklagerHarmVerdict.StoppedAttacker:
                    return "the victim is not innocent: a harmless creature that attacked a crew member within " + SelfDefenceSeconds + " s";
                case AnklagerHarmVerdict.VictimGuilty:
                    return "the victim is not innocent: Angry or higher at the attacker's first hit";
                case AnklagerHarmVerdict.NotJudged:
                    return "the attacker is a monster the Anklager does not judge";
                case AnklagerHarmVerdict.AttackerDead:
                    return "the attacker is dead and forgiven";
                default:
                    return verdict.ToString();
            }
        }
    }

    /// <summary>
    /// One actor's guilt in one ledger. The two counters never decay. <see cref="ProvokeCount"/> is kept only in an
    /// Anklager's own ledger: the hit points dealt to that Anklager, counted toward Final Judgement.
    /// </summary>
    internal sealed class AnklagerWitnessRecord
    {
        internal float Injury;
        internal float Murder;
        internal float Provocation;
        internal float ProvokeCount;
        internal double MurderAt = double.NegativeInfinity;
        internal double LastCrime = double.NegativeInfinity;
        internal int Murders;
        internal int Injuries;

        internal float Score => Injury + Murder + Provocation;

        internal void AddCrime(AnklagerCrimeKind kind, float points, double now, float softCap)
        {
            points = Math.Max(points, 0f);
            if (kind == AnklagerCrimeKind.Murder)
            {
                Murder += points;
                MurderAt = now;
                Murders++;
            }
            else
            {
                Injury += points;
                Injuries++;
            }

            LastCrime = now;
            Cap(softCap);
        }

        /// <summary>Hits on the Anklager: guilt that is no crime, and the count toward Final Judgement.</summary>
        internal void AddProvocation(float hitPoints, float softCap)
        {
            hitPoints = Math.Max(hitPoints, 0f);
            Provocation += hitPoints * AnklagerWitnessRules.GuiltPerHitPoint;
            ProvokeCount += hitPoints;
            Cap(softCap);
        }

        internal void Decay(float seconds, double now, in AnklagerWitnessSettings settings)
        {
            float loss = settings.DecayPerMinute / 60f * seconds;
            Injury = Math.Max(0f, Injury - loss);
            Provocation = Math.Max(0f, Provocation - loss);
            ProvokeCount = Math.Max(0f, ProvokeCount - loss * AnklagerWitnessRules.ProvokeCountDecayShare / AnklagerWitnessRules.GuiltPerHitPoint);
            if (now - MurderAt > settings.MurderMemorySeconds)
                Murder = Math.Max(0f, Murder - loss * AnklagerWitnessRules.MurderDecayShare);
        }

        /// <summary>
        /// Death's forgiveness: injury, provocation and the provocation count go, <paramref name="keep"/> of the kill
        /// guilt stays; with none kept the clocks reset too. The counters stay.
        /// </summary>
        internal void Forgive(float keep)
        {
            Injury = 0f;
            Provocation = 0f;
            ProvokeCount = 0f;
            Murder *= Math.Max(0f, Math.Min(keep, 1f));
            if (keep > 0f)
                return;

            MurderAt = double.NegativeInfinity;
            LastCrime = double.NegativeInfinity;
        }

        // The excess over the cap comes off the injury guilt only, so kills and provocation may pass it.
        private void Cap(float softCap)
        {
            float over = Score - softCap;
            if (over > 0f)
                Injury = Math.Max(0f, Injury - over);
        }
    }

    /// <summary>The config's harmless creatures: comma-separated enemy type names, matched without case.</summary>
    internal sealed class AnklagerWitnessHarmlessList
    {
        private string _source;
        private string[] _names = Array.Empty<string>();

        /// <summary>True when <paramref name="enemyName"/> is on <paramref name="list"/>; the list is parsed again only when it changes.</summary>
        internal bool Contains(string list, string enemyName)
        {
            if (!ReferenceEquals(list, _source))
            {
                _source = list;
                _names = Parse(list);
            }

            if (string.IsNullOrWhiteSpace(enemyName))
                return false;

            string name = enemyName.Trim();
            for (int i = 0; i < _names.Length; i++)
            {
                if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        internal static string[] Parse(string list)
        {
            if (string.IsNullOrWhiteSpace(list))
                return Array.Empty<string>();

            string[] parts = list.Split(',');
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length > 0)
                    parts[count++] = part;
            }

            Array.Resize(ref parts, count);
            return parts;
        }
    }
}
