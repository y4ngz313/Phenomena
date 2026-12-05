using System;
using System.Collections.Generic;
using DunGen;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// Host-only round-cached index of DunGen tiles and their lockable doors (regular <see cref="DoorLock"/>s
    /// with <c>canBeLocked == true</c> excluding <c>BathroomShowerDoor</c> and ship doors, plus big powered
    /// doors <see cref="TerminalAccessibleObject"/> with <c>isBigDoor == true</c>). Built at most once per
    /// dungeon load (refreshed once when <c>dungeonFinishedGeneratingForAllPlayers</c> flips true if built
    /// earlier) and cleared on <c>RoundManager.UnloadSceneObjectsEarly</c> and <c>RoundReset</c>.
    /// </summary>
    internal static class BoiledOneRoomMap
    {
        private struct CachedDoor
        {
            public NetworkBehaviour Behaviour;
            public DoorLock Regular;
            public BoiledOneDoorKind Kind;
            public int TwinIndex;
        }

        private static readonly List<BoiledOneBox> TileBoxes = new List<BoiledOneBox>();
        private static readonly List<string> TileNames = new List<string>();
        private static readonly List<CachedDoor> Doors = new List<CachedDoor>();
        private static List<int>[] _tileDoors = Array.Empty<List<int>>();

        // Build scratch (cleared before Build returns).
        private static readonly List<Tile> ScratchTiles = new List<Tile>();
        private static readonly Dictionary<Tile, int> ScratchTileIndices = new Dictionary<Tile, int>();
        private static readonly HashSet<Doorway> ScratchDoorwaysSeen = new HashSet<Doorway>();
        private static readonly List<BoiledOneDoorwayInfo> ScratchDoorways = new List<BoiledOneDoorwayInfo>();
        private static readonly List<BoiledOneMappedDoor> ScratchMappedDoors = new List<BoiledOneMappedDoor>();
        private static readonly Dictionary<DoorLock, int> ScratchRegularIndices = new Dictionary<DoorLock, int>();
        private static readonly HashSet<GameObject> ScratchDoorObjects = new HashSet<GameObject>();

        // Query scratch (reused across queries; zero per-query heap allocations).
        private static readonly List<BoiledOneDoorCandidate> ScratchRoomCandidates = new List<BoiledOneDoorCandidate>(16);
        private static readonly List<int> ScratchSelected = new List<int>(16);

        private static bool _built;
        private static Dungeon _builtDungeon;
        private static int _builtSeed;
        private static bool _builtAfterSyncedProps;
        private static bool _hasStartRoomBounds;
        private static BoiledOneBox _startRoomBounds;
        private static int _startRoomTileIndex = -1;

        internal static int TileCount => TileBoxes.Count;

        internal static bool HasDungeon => _built && _builtDungeon != null && TileBoxes.Count > 0;

        /// <summary>Host: ensures the round's tile/door index is built for the active dungeon.</summary>
        internal static void EnsureBuilt(RoundManager round)
        {
            if (round == null)
                return;

            Dungeon dungeon = round.dungeonGenerator != null && round.dungeonGenerator.Generator != null
                ? round.dungeonGenerator.Generator.CurrentDungeon
                : null;
            int seed = StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0;
            bool afterSyncedProps = round.dungeonFinishedGeneratingForAllPlayers;

            if (_built
                && ReferenceEquals(_builtDungeon, dungeon)
                && _builtSeed == seed
                && (!afterSyncedProps || _builtAfterSyncedProps))
            {
                return;
            }

            Build(round, dungeon, seed, afterSyncedProps);
        }

        /// <summary>Clears cached tiles, doors, and dungeon references at round end or scene unload.</summary>
        internal static void Clear()
        {
            TileBoxes.Clear();
            TileNames.Clear();
            Doors.Clear();
            _tileDoors = Array.Empty<List<int>>();
            _built = false;
            _builtDungeon = null;
            _builtSeed = 0;
            _builtAfterSyncedProps = false;
            _hasStartRoomBounds = false;
            _startRoomBounds = default;
            _startRoomTileIndex = -1;
        }

        /// <summary>Returns the tile index containing <paramref name="position"/>, or -1 if outside every tile.</summary>
        internal static int TileOf(Vector3 position)
        {
            if (!HasDungeon)
                return -1;

            int tile = BoiledOneRoomMapRules.TileOf(
                ToPoint(position + Vector3.up * 0.25f),
                TileBoxes,
                _hasStartRoomBounds,
                in _startRoomBounds,
                _startRoomTileIndex);
            if (tile >= 0)
                return tile;

            return BoiledOneRoomMapRules.TileOf(
                ToPoint(position),
                TileBoxes,
                _hasStartRoomBounds,
                in _startRoomBounds,
                _startRoomTileIndex);
        }

        /// <summary>Returns true when <paramref name="point"/> lies inside <paramref name="tileIndex"/>.</summary>
        internal static bool IsPointInTile(int tileIndex, Vector3 point)
        {
            if ((uint)tileIndex >= (uint)TileBoxes.Count)
                return false;

            BoiledOnePoint lifted = ToPoint(point + Vector3.up * 0.25f);
            if (TileBoxes[tileIndex].Contains(lifted))
                return true;

            if (tileIndex == _startRoomTileIndex && _hasStartRoomBounds && _startRoomBounds.Contains(lifted))
                return true;

            BoiledOnePoint raw = ToPoint(point);
            return TileBoxes[tileIndex].Contains(raw)
                || (tileIndex == _startRoomTileIndex && _hasStartRoomBounds && _startRoomBounds.Contains(raw));
        }

        internal static string TileName(int tileIndex)
            => (uint)tileIndex < (uint)TileNames.Count ? TileNames[tileIndex] : "<none>";

        /// <summary>
        /// True when <paramref name="targetPosition"/> lies in a dungeon tile with at least one
        /// currently lockable, unlocked, unheld door; outputs that tile's index.
        /// </summary>
        internal static bool TryGetQualifyingRoom(Vector3 targetPosition, out int tileIndex)
        {
            tileIndex = TileOf(targetPosition);
            if (tileIndex < 0)
                return false;

            FillRoomCandidates(tileIndex);
            if (ScratchRoomCandidates.Count == 0)
                return false;

            return BoiledOneDoorRules.HasEligibleRoomDoor(ScratchRoomCandidates);
        }

        /// <summary>
        /// Fills <paramref name="into"/> with every currently lockable door belonging to
        /// <paramref name="tileIndex"/> (skipping locked, lockpicked, already-held, unspawned,
        /// non-lockable, and destroyed doors; pairing double doors cleanly). Returns count added.
        /// </summary>
        internal static int CollectEligibleRoomDoors(int tileIndex, List<NetworkBehaviour> into)
        {
            into.Clear();
            if ((uint)tileIndex >= (uint)_tileDoors.Length)
                return 0;

            List<int> roomDoorIndices = _tileDoors[tileIndex];
            if (roomDoorIndices.Count == 0)
                return 0;

            FillRoomCandidates(tileIndex);
            BoiledOneDoorRules.SelectRoomDoors(ScratchRoomCandidates, ScratchSelected);
            for (int i = 0; i < ScratchSelected.Count; i++)
            {
                int globalIndex = roomDoorIndices[ScratchSelected[i]];
                NetworkBehaviour behaviour = Doors[globalIndex].Behaviour;
                if (behaviour != null && behaviour.IsSpawned)
                    into.Add(behaviour);
            }

            return into.Count;
        }

        private static void FillRoomCandidates(int tileIndex)
        {
            ScratchRoomCandidates.Clear();
            List<int> roomDoorIndices = _tileDoors[tileIndex];
            int count = roomDoorIndices.Count;
            if (count == 0)
                return;

            for (int localIndex = 0; localIndex < count; localIndex++)
            {
                CachedDoor cached = Doors[roomDoorIndices[localIndex]];
                NetworkBehaviour door = cached.Behaviour;
                bool alive = door != null;
                DoorLock regular = cached.Regular;
                bool isRegular = cached.Kind == BoiledOneDoorKind.Regular;

                int localTwin = -1;
                if (cached.TwinIndex >= 0)
                    localTwin = roomDoorIndices.IndexOf(cached.TwinIndex);

                ScratchRoomCandidates.Add(new BoiledOneDoorCandidate
                {
                    Kind = cached.Kind,
                    Networked = alive && door.IsSpawned,
                    CanBeLocked = alive && (!isRegular || (regular != null && regular.canBeLocked)),
                    InShip = false,
                    Locked = isRegular && regular != null && regular.isLocked,
                    BeingPicked = isRegular && regular != null && regular.isPickingLock,
                    Held = alive && BoiledOneDoorHold.IsHeld(door),
                    HasTwin = localTwin >= 0,
                    Twin = localTwin,
                });
            }
        }

        private static void Build(RoundManager round, Dungeon dungeon, int seed, bool afterSyncedProps)
        {
            Clear();
            _built = true;
            _builtDungeon = dungeon;
            _builtSeed = seed;
            _builtAfterSyncedProps = afterSyncedProps;

            if (dungeon == null || dungeon.AllTiles == null || dungeon.AllTiles.Count == 0)
                return;

            try
            {
                ReadTiles(dungeon);
                ReadDoorways();
                ReadStartRoomBounds(round);
                CollectDoors();

                _tileDoors = new List<int>[TileBoxes.Count];
                for (int i = 0; i < _tileDoors.Length; i++)
                    _tileDoors[i] = new List<int>(4);

                BoiledOneRoomMapRules.MapDoorsToTiles(
                    TileBoxes,
                    ScratchDoorways,
                    ScratchMappedDoors,
                    _hasStartRoomBounds,
                    in _startRoomBounds,
                    _startRoomTileIndex,
                    _tileDoors);

                int lockableRooms = 0;
                for (int i = 0; i < _tileDoors.Length; i++)
                {
                    if (_tileDoors[i].Count > 0)
                        lockableRooms++;
                }

                Plugin.Log?.LogInfo(
                    $"[BoiledOne] Room map built (syncedProps={afterSyncedProps}): tiles={TileBoxes.Count} " +
                    $"doorways={ScratchDoorways.Count} doors={Doors.Count} lockableRooms={lockableRooms}.");
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"[BoiledOne] Room map build failed; falling back to non-room nightmare flashes: {e.Message}");
                TileBoxes.Clear();
                TileNames.Clear();
                Doors.Clear();
                _tileDoors = Array.Empty<List<int>>();
            }
            finally
            {
                ScratchTiles.Clear();
                ScratchTileIndices.Clear();
                ScratchDoorwaysSeen.Clear();
                ScratchDoorways.Clear();
                ScratchMappedDoors.Clear();
                ScratchRegularIndices.Clear();
                ScratchDoorObjects.Clear();
            }
        }

        private static void ReadTiles(Dungeon dungeon)
        {
            for (int i = 0; i < dungeon.AllTiles.Count; i++)
            {
                Tile tile = dungeon.AllTiles[i];
                if (tile == null)
                    continue;

                ScratchTileIndices[tile] = ScratchTiles.Count;
                ScratchTiles.Add(tile);
                TileBoxes.Add(ToBox(tile.Bounds));
                TileNames.Add(tile.name);
            }
        }

        private static void ReadDoorways()
        {
            for (int t = 0; t < ScratchTiles.Count; t++)
            {
                List<Doorway> used = ScratchTiles[t].UsedDoorways;
                if (used == null)
                    continue;

                for (int i = 0; i < used.Count; i++)
                {
                    Doorway doorway = used[i];
                    if (doorway == null || !ScratchDoorwaysSeen.Add(doorway))
                        continue;

                    int tileIndex = IndexOf(doorway.Tile);
                    int peerIndex = doorway.ConnectedDoorway != null ? IndexOf(doorway.ConnectedDoorway.Tile) : -1;
                    ScratchDoorways.Add(new BoiledOneDoorwayInfo
                    {
                        Position = ToPoint(doorway.transform.position),
                        TileIndex = tileIndex,
                        PeerTileIndex = peerIndex,
                    });
                }
            }
        }

        private static void ReadStartRoomBounds(RoundManager round)
        {
            Collider special = round.startRoomSpecialBounds;
            if (special == null)
                return;

            _hasStartRoomBounds = true;
            _startRoomBounds = ToBox(special.bounds);
            _startRoomTileIndex = BoiledOneRoomMapRules.FindStartRoomTile(TileBoxes, true, in _startRoomBounds);
        }

        private static void CollectDoors()
        {
            Collider ship = StartOfRound.Instance != null ? StartOfRound.Instance.shipBounds : null;
            bool hasShip = ship != null;
            Bounds shipBounds = hasShip ? ship.bounds : default;

            DoorLock[] regularDoors = UnityEngine.Object.FindObjectsByType<DoorLock>(FindObjectsSortMode.None);
            for (int i = 0; i < regularDoors.Length; i++)
            {
                DoorLock door = regularDoors[i];
                if (door == null || !door.TryGetComponent(out AnimatedObjectTrigger _))
                    continue;

                int index = Doors.Count;
                ScratchRegularIndices[door] = index;
                ScratchDoorObjects.Add(door.gameObject);
                Doors.Add(new CachedDoor
                {
                    Behaviour = door,
                    Regular = door,
                    Kind = BoiledOneDoorKind.Regular,
                    TwinIndex = -1,
                });

                Vector3 pos = door.transform.position;
                ScratchMappedDoors.Add(new BoiledOneMappedDoor
                {
                    Position = ToPoint(pos),
                    ParentTileIndex = IndexOf(door.GetComponentInParent<Tile>()),
                    Networked = door.IsSpawned,
                    CanBeLocked = door.canBeLocked,
                    InShip = hasShip && shipBounds.Contains(pos),
                    ExcludedName = HasExcludedDoorName(door.transform),
                });
            }

            // Link mutual twin pairs among regular doors.
            for (int i = 0; i < Doors.Count; i++)
            {
                DoorLock door = Doors[i].Regular;
                if (door == null || door.twinDoor == null)
                    continue;
                if (!ScratchRegularIndices.TryGetValue(door.twinDoor, out int twin) || twin == i)
                    continue;
                if (door.twinDoor.twinDoor != door)
                    continue;

                CachedDoor cached = Doors[i];
                cached.TwinIndex = twin;
                Doors[i] = cached;

                BoiledOneMappedDoor mapped = ScratchMappedDoors[i];
                mapped.HasTwin = true;
                mapped.Twin = twin;
                ScratchMappedDoors[i] = mapped;
            }

            TerminalAccessibleObject[] terminalObjects =
                UnityEngine.Object.FindObjectsByType<TerminalAccessibleObject>(FindObjectsSortMode.None);
            for (int i = 0; i < terminalObjects.Length; i++)
            {
                TerminalAccessibleObject door = terminalObjects[i];
                if (door == null || !door.isBigDoor || !door.TryGetComponent(out AnimatedObjectTrigger _))
                    continue;
                if (ScratchDoorObjects.Contains(door.gameObject))
                    continue;

                Doors.Add(new CachedDoor
                {
                    Behaviour = door,
                    Regular = null,
                    Kind = BoiledOneDoorKind.Big,
                    TwinIndex = -1,
                });

                Vector3 pos = door.transform.position;
                ScratchMappedDoors.Add(new BoiledOneMappedDoor
                {
                    Position = ToPoint(pos),
                    ParentTileIndex = IndexOf(door.GetComponentInParent<Tile>()),
                    Networked = door.IsSpawned,
                    CanBeLocked = true,
                    InShip = hasShip && shipBounds.Contains(pos),
                    ExcludedName = false,
                });
            }
        }

        private static bool HasExcludedDoorName(Transform transform)
        {
            if (transform == null)
                return false;
            if (BoiledOneRoomMapRules.IsExcludedDoorName(transform.name))
                return true;
            Transform parent = transform.parent;
            return parent != null && BoiledOneRoomMapRules.IsExcludedDoorName(parent.name);
        }

        private static int IndexOf(Tile tile)
            => tile != null && ScratchTileIndices.TryGetValue(tile, out int index) ? index : -1;

        private static BoiledOnePoint ToPoint(Vector3 point) => new BoiledOnePoint(point.x, point.y, point.z);

        private static BoiledOneBox ToBox(Bounds bounds)
            => new BoiledOneBox(bounds.min.x, bounds.min.y, bounds.min.z, bounds.max.x, bounds.max.y, bounds.max.z);
    }
}
