namespace Y4NGZAnklager
{
    /// <summary>
    /// The blast as the other parts need it. Host only. The blast itself is the Attacking state: the pursuit asks
    /// <see cref="CanBlast"/> and, on true, ends with <see cref="AnklagerStep.Chain"/> to Attacking.
    /// </summary>
    internal interface IAnklagerJudgement
    {
        /// <summary>
        /// 0 to 1: the share of the lines from the head's light to the actor's eyes, centre and feet that nothing
        /// solid blocks. 0 is full cover; players and creatures never block.
        /// </summary>
        float Exposure(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>The blast is off cooldown. Read every host frame.</summary>
        bool BlastReady(AnklagerAI anklager);

        /// <summary>The quick blast would fire at the actor now: off cooldown, in reach, in sight and not in full cover.</summary>
        bool CanBlast(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>
        /// Rebukes the actor now if the rebuke is off its own cooldown. The stalking behaviour asks every tick
        /// while the accused is within reach. True when a rebuke happened.
        /// </summary>
        bool TryRebuke(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>
        /// What every speed the Anklager moves at is multiplied by now: 1 normally, less for a while after a blast.
        /// Whoever sets the agent's speed multiplies by it.
        /// </summary>
        float SpeedFactor(AnklagerAI anklager);

        /// <summary>
        /// A blast of any Anklager struck the actor in the last few seconds: killed, removed or damaged it. Whoever
        /// settles who killed someone asks it and names no other killer for such a death.
        /// </summary>
        bool StruckRecently(AnklagerActor actor);

        /// <summary>
        /// The actor can be judged: every player, and an enemy only when a blast can kill, damage or remove it. One
        /// that cannot is never an offender, a target, rebuked or fired at; the ledger asks before it records an
        /// offender.
        /// </summary>
        bool CanBeJudged(AnklagerActor actor);
    }

    /// <summary>The blast and the rebuke before they exist: everyone is in cover, it is never ready and nobody is rebuked.</summary>
    internal sealed class AnklagerNoJudgement : IAnklagerJudgement
    {
        public float Exposure(AnklagerAI anklager, AnklagerActor actor) => 0f;

        public bool BlastReady(AnklagerAI anklager) => false;

        public bool CanBlast(AnklagerAI anklager, AnklagerActor actor) => false;

        public bool TryRebuke(AnklagerAI anklager, AnklagerActor actor) => false;

        public float SpeedFactor(AnklagerAI anklager) => 1f;

        public bool StruckRecently(AnklagerActor actor) => false;

        public bool CanBeJudged(AnklagerActor actor) => true;
    }
}
