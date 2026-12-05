namespace Y4NGZAnklager
{
    /// <summary>
    /// Who is guilty of what. One ledger holds everything that happened; each Anklager also has its own ledger of
    /// what it perceived, and its behaviour reads only that one. Host only.
    /// </summary>
    internal interface IAnklagerLedger
    {
        /// <summary>The actor's guilt as this Anklager perceived it.</summary>
        float Score(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>The actor's stage as this Anklager perceived it. Read every host frame.</summary>
        AnklagerStage Stage(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>Angry or higher as this Anklager perceived it, or it called judgement on itself by hitting this Anklager: its blast may hurt the actor.</summary>
        bool IsKnownGuilty(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>The actor's stage in the ledger of everything that happened, perceived or not.</summary>
        AnklagerStage GlobalStage(AnklagerActor actor);

        /// <summary>The highest stage any live Anklager perceived for the actor.</summary>
        AnklagerStage KnownStage(AnklagerActor actor);

        /// <summary>This Anklager rebuked the actor now; a crime soon after weighs more in its ledger.</summary>
        void NoteRebuke(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>Clears the actor's guilt in every ledger, as its death does, and raises <see cref="IAnklagerWitness.Forgiven"/>.</summary>
        void Forgive(AnklagerActor actor);
    }

    /// <summary>The ledger before one exists: nobody is guilty.</summary>
    internal sealed class AnklagerNoLedger : IAnklagerLedger
    {
        public float Score(AnklagerAI anklager, AnklagerActor actor) => 0f;

        public AnklagerStage Stage(AnklagerAI anklager, AnklagerActor actor) => AnklagerStage.Peaceful;

        public bool IsKnownGuilty(AnklagerAI anklager, AnklagerActor actor) => false;

        public AnklagerStage GlobalStage(AnklagerActor actor) => AnklagerStage.Peaceful;

        public AnklagerStage KnownStage(AnklagerActor actor) => AnklagerStage.Peaceful;

        public void NoteRebuke(AnklagerAI anklager, AnklagerActor actor)
        {
        }

        public void Forgive(AnklagerActor actor)
        {
        }
    }
}
