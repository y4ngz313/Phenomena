using System;
using System.Collections.Generic;

namespace Y4NGZBoiledOne
{
    /// <summary>Unity-free 3D point in metres for DunGen room/door topology rules.</summary>
    internal readonly struct BoiledOnePoint
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public BoiledOnePoint(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static BoiledOnePoint Midpoint(BoiledOnePoint a, BoiledOnePoint b)
            => new BoiledOnePoint((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f, (a.Z + b.Z) * 0.5f);

        public static float PlanarDistanceSquared(BoiledOnePoint a, BoiledOnePoint b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }

        public static float PlanarDistance(BoiledOnePoint a, BoiledOnePoint b)
            => (float)Math.Sqrt(PlanarDistanceSquared(a, b));
    }

    /// <summary>Unity-free axis-aligned bounding box matching Unity's <c>Bounds</c> semantics (inclusive edges).</summary>
    internal readonly struct BoiledOneBox
    {
        public readonly float MinX, MinY, MinZ;
        public readonly float MaxX, MaxY, MaxZ;

        public BoiledOneBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            MinX = Math.Min(minX, maxX);
            MinY = Math.Min(minY, maxY);
            MinZ = Math.Min(minZ, maxZ);
            MaxX = Math.Max(minX, maxX);
            MaxY = Math.Max(minY, maxY);
            MaxZ = Math.Max(minZ, maxZ);
        }

        public float Volume => (MaxX - MinX) * (MaxY - MinY) * (MaxZ - MinZ);

        public BoiledOnePoint Center => new BoiledOnePoint(
            (MinX + MaxX) * 0.5f,
            (MinY + MaxY) * 0.5f,
            (MinZ + MaxZ) * 0.5f);

        public bool Contains(BoiledOnePoint point)
            => point.X >= MinX && point.X <= MaxX
                && point.Y >= MinY && point.Y <= MaxY
                && point.Z >= MinZ && point.Z <= MaxZ;

        public bool Intersects(in BoiledOneBox other)
            => MinX <= other.MaxX && MaxX >= other.MinX
                && MinY <= other.MaxY && MaxY >= other.MinY
                && MinZ <= other.MaxZ && MaxZ >= other.MinZ;

        public float OverlapVolume(in BoiledOneBox other)
        {
            float ox = Math.Min(MaxX, other.MaxX) - Math.Max(MinX, other.MinX);
            if (ox <= 0f)
                return 0f;
            float oy = Math.Min(MaxY, other.MaxY) - Math.Max(MinY, other.MinY);
            if (oy <= 0f)
                return 0f;
            float oz = Math.Min(MaxZ, other.MaxZ) - Math.Max(MinZ, other.MinZ);
            return oz > 0f ? ox * oy * oz : 0f;
        }
    }

    /// <summary>One DunGen used doorway and the two tiles it connects.</summary>
    internal struct BoiledOneDoorwayInfo
    {
        public BoiledOnePoint Position;
        public int TileIndex;
        public int PeerTileIndex;
    }

    /// <summary>Static round-build descriptor for one spawned door.</summary>
    internal struct BoiledOneMappedDoor
    {
        public BoiledOnePoint Position;
        public int ParentTileIndex;
        public bool Networked;
        public bool CanBeLocked;
        public bool InShip;
        public bool ExcludedName;
        public bool HasTwin;
        public int Twin;
    }

    /// <summary>
    /// Unity-free DunGen room and lockable-door matching rules. Maps spawned lockable doors to tiles
    /// via doorway proximity (1.25 m XZ / 2.0 m Y) and tile bounds containment (for internal room
    /// doors such as Mansion bedrooms and Factory DoubleDoorRoom), and resolves a point's current
    /// tile by smallest containing volume with <c>startRoomSpecialBounds</c> fallback.
    /// </summary>
    internal static class BoiledOneRoomMapRules
    {
        private const string ShowerDoorName = "BathroomShowerDoor";

        internal static bool IsExcludedDoorName(string name)
            => !string.IsNullOrEmpty(name)
                && name.IndexOf(ShowerDoorName, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Picks the tile whose bounds contain <paramref name="point"/>: smallest volume wins, ties
        /// by lowest tile index. Falls back to <paramref name="startRoomTileIndex"/> when no tile
        /// contains the point and <paramref name="startRoomBounds"/> does. Returns -1 when outside
        /// every tile and the start room.
        /// </summary>
        internal static int TileOf(BoiledOnePoint point, IReadOnlyList<BoiledOneBox> tileBoxes,
            bool hasStartRoomBounds, in BoiledOneBox startRoomBounds, int startRoomTileIndex)
        {
            int found = -1;
            float smallest = float.PositiveInfinity;
            for (int i = 0; i < tileBoxes.Count; i++)
            {
                BoiledOneBox box = tileBoxes[i];
                if (!box.Contains(point))
                    continue;

                float volume = box.Volume;
                if (volume < smallest)
                {
                    smallest = volume;
                    found = i;
                }
            }

            if (found >= 0)
                return found;

            if (hasStartRoomBounds
                && startRoomTileIndex >= 0
                && startRoomTileIndex < tileBoxes.Count
                && startRoomBounds.Contains(point))
            {
                return startRoomTileIndex;
            }

            return -1;
        }

        /// <summary>
        /// Resolves which dungeon tile corresponds to <c>RoundManager.startRoomSpecialBounds</c>:
        /// smallest tile containing its centre, else the tile with the largest positive overlap
        /// volume with <paramref name="startRoomBounds"/>, else tile 0.
        /// </summary>
        internal static int FindStartRoomTile(IReadOnlyList<BoiledOneBox> tileBoxes,
            bool hasStartRoomBounds, in BoiledOneBox startRoomBounds)
        {
            if (!hasStartRoomBounds || tileBoxes.Count == 0)
                return -1;

            BoiledOnePoint center = startRoomBounds.Center;
            int containing = TileOf(center, tileBoxes, false, default, -1);
            if (containing >= 0)
                return containing;

            int best = -1;
            float bestOverlap = 0f;
            float bestVolume = float.PositiveInfinity;
            for (int i = 0; i < tileBoxes.Count; i++)
            {
                BoiledOneBox box = tileBoxes[i];
                float overlap = box.OverlapVolume(in startRoomBounds);
                if (overlap <= 0f)
                    continue;

                float volume = box.Volume;
                if (overlap > bestOverlap || (overlap == bestOverlap && volume < bestVolume))
                {
                    bestOverlap = overlap;
                    bestVolume = volume;
                    best = i;
                }
            }

            return best >= 0 ? best : 0;
        }

        internal static bool DoorwayMatches(BoiledOnePoint doorPos, BoiledOnePoint doorwayPos)
        {
            float maxHoriz = BoiledOneDoorTuning.DoorwayMatchHorizontalMetres;
            float maxVert = BoiledOneDoorTuning.DoorwayMatchVerticalMetres;
            return BoiledOnePoint.PlanarDistanceSquared(doorPos, doorwayPos) <= maxHoriz * maxHoriz
                && Math.Abs(doorPos.Y - doorwayPos.Y) <= maxVert;
        }

        /// <summary>
        /// Assigns every statically lockable door (and mutual twin pair) to the tiles whose room it
        /// borders or sits inside. A door matching one or more used doorways joins both sides of
        /// every matched doorway (plus its parent tile if known). A door matching no doorway
        /// (internal room door) joins its parent tile and the tile containing its position.
        /// </summary>
        internal static void MapDoorsToTiles(
            IReadOnlyList<BoiledOneBox> tileBoxes,
            IReadOnlyList<BoiledOneDoorwayInfo> doorways,
            IReadOnlyList<BoiledOneMappedDoor> doors,
            bool hasStartRoomBounds,
            in BoiledOneBox startRoomBounds,
            int startRoomTileIndex,
            List<int>[] tileDoors)
        {
            int tileCount = tileBoxes.Count;
            for (int t = 0; t < tileCount; t++)
                tileDoors[t].Clear();

            for (int i = 0; i < doors.Count; i++)
            {
                int twin = MutualTwinOf(doors, i);
                if (twin >= 0 && twin < i)
                    continue;

                if (!StaticallyEligible(doors[i]))
                    continue;
                if (twin >= 0 && !StaticallyEligible(doors[twin]))
                    continue;

                BoiledOnePoint posA = doors[i].Position;
                BoiledOnePoint posB = twin >= 0 ? doors[twin].Position : posA;
                BoiledOnePoint mid = twin >= 0 ? BoiledOnePoint.Midpoint(posA, posB) : posA;

                bool matchedDoorway = false;
                for (int d = 0; d < doorways.Count; d++)
                {
                    BoiledOneDoorwayInfo doorway = doorways[d];
                    bool hit = DoorwayMatches(posA, doorway.Position)
                        || (twin >= 0 && (DoorwayMatches(posB, doorway.Position) || DoorwayMatches(mid, doorway.Position)));
                    if (!hit)
                        continue;

                    matchedDoorway = true;
                    AddUnitToTile(tileDoors, tileCount, doorway.TileIndex, i, twin);
                    AddUnitToTile(tileDoors, tileCount, doorway.PeerTileIndex, i, twin);
                }

                AddUnitToTile(tileDoors, tileCount, doors[i].ParentTileIndex, i, twin);
                if (twin >= 0)
                    AddUnitToTile(tileDoors, tileCount, doors[twin].ParentTileIndex, i, twin);

                if (!matchedDoorway)
                {
                    int tileMid = TileOf(mid, tileBoxes, hasStartRoomBounds, in startRoomBounds, startRoomTileIndex);
                    AddUnitToTile(tileDoors, tileCount, tileMid, i, twin);

                    if (twin >= 0)
                    {
                        int tileA = TileOf(posA, tileBoxes, hasStartRoomBounds, in startRoomBounds, startRoomTileIndex);
                        int tileB = TileOf(posB, tileBoxes, hasStartRoomBounds, in startRoomBounds, startRoomTileIndex);
                        AddUnitToTile(tileDoors, tileCount, tileA, i, twin);
                        AddUnitToTile(tileDoors, tileCount, tileB, i, twin);
                    }
                }
            }
        }

        private static bool StaticallyEligible(in BoiledOneMappedDoor door)
            => door.Networked && door.CanBeLocked && !door.InShip && !door.ExcludedName;

        private static int MutualTwinOf(IReadOnlyList<BoiledOneMappedDoor> doors, int index)
        {
            BoiledOneMappedDoor door = doors[index];
            if (!door.HasTwin || door.Twin == index || door.Twin < 0 || door.Twin >= doors.Count)
                return -1;
            BoiledOneMappedDoor twin = doors[door.Twin];
            return twin.HasTwin && twin.Twin == index ? door.Twin : -1;
        }

        private static void AddUnitToTile(List<int>[] tileDoors, int tileCount, int tileIndex, int first, int twin)
        {
            if ((uint)tileIndex >= (uint)tileCount)
                return;

            List<int> list = tileDoors[tileIndex];
            if (!list.Contains(first))
                list.Add(first);
            if (twin >= 0 && !list.Contains(twin))
                list.Add(twin);
        }
    }
}
