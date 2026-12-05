namespace Y4NGZAnklager
{
    /// <summary>The ground S5's moves cross, as the watcher answers it. <typeparamref name="TPoint"/> is a position.</summary>
    internal interface IAnklagerJudgementGround<TPoint>
    {
        /// <summary>The goal itself, or the nearest point just outside the ship toward the Anklager.</summary>
        TPoint OutsideShip(TPoint goal);

        float SqrDistance(TPoint a, TPoint b);
    }

    /// <summary>Where S5's moves go.</summary>
    internal static class AnklagerJudgementMoves
    {
        /// <summary>
        /// The destination of a move toward <paramref name="goal"/>: always the ship rule's answer, so no move ends
        /// inside the ship. False, and no move, when the Anklager already stands within the tolerance of that
        /// destination; a goal inside the ship then stops it outside instead of pressing it against the hull.
        /// </summary>
        internal static bool TryDestination<TPoint>(IAnklagerJudgementGround<TPoint> ground, TPoint position, TPoint goal,
            float toleranceMetres, out TPoint destination)
        {
            destination = ground.OutsideShip(goal);
            return ground.SqrDistance(position, destination) > toleranceMetres * toleranceMetres;
        }
    }
}
