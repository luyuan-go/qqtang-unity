using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Qqtang.Core.Battle
{
    public enum CellCollision : byte
    {
        Open = 0,
        Breakable = 1,
        Solid = 2
    }

    public struct GridCell : IEquatable<GridCell>
    {
        public short Row;
        public short Col;

        public GridCell(int row, int col)
        {
            Row = (short)row;
            Col = (short)col;
        }

        public bool Equals(GridCell other) => Row == other.Row && Col == other.Col;
        public override bool Equals(object obj) => obj is GridCell other && Equals(other);
        public override int GetHashCode() => (Row << 16) ^ (ushort)Col;
        public override string ToString() => $"({Row},{Col})";
    }

    public sealed class MapElementDef
    {
        public uint Id;
        public int LifeTime = -1;
        public uint CanMove;
        public int Width = 1;
        public int Height = 1;
        public int OffsetX;
        public int OffsetY;
        public bool CanHide;
        public uint[] GridAttrs = { 0 };
    }

    /// <summary>
    /// Exact visual anchor record for one positive entry in a .map layer.
    /// Layer 2 = Ground, Layer 1 = Scene/Obstacles, Layer 0 = Foreground/Canopy (bushes/arches).
    /// Negative continuation markers in multi-tile objects never create extra MapVisualObjects.
    /// </summary>
    public sealed class MapVisualObject
    {
        public int Layer;
        public int ElementId;
        public int AnchorRow;
        public int AnchorCol;
        public int FootprintWidth = 1;
        public int FootprintHeight = 1;
        public int OffsetX;
        public int OffsetY;
        public bool CanHide;
        public bool IsBreakable;
        public bool IsPushable;

        public MapVisualObject Clone() => new MapVisualObject
        {
            Layer = Layer,
            ElementId = ElementId,
            AnchorRow = AnchorRow,
            AnchorCol = AnchorCol,
            FootprintWidth = FootprintWidth,
            FootprintHeight = FootprintHeight,
            OffsetX = OffsetX,
            OffsetY = OffsetY,
            CanHide = CanHide,
            IsBreakable = IsBreakable,
            IsPushable = IsPushable
        };
    }

    public struct BattleCell
    {
        public CellCollision Collision;
        public bool FlamePassable;
        // Full native GridAttr: player traversal bits 0..3, flame bits 8..11 (005ef1aa / 005ef20f).
        public uint NativeGridAttr;
        public bool NativeGridAttrSet;
        // FUN_005cfc10 queries only the serialized layer-zero object at the actor origin.
        public uint NativePlayerExitAttr;
        public bool NativePlayerExitAttrSet;
        public bool MapElementOccupied;
        // Native push producers (FUN_0060cac9): normal actors use canMove&2, the panda avatar uses LifeTime>=0.
        public bool Pushable;
        public bool PandaPushable;
        // CMapElem +0x2c contact counter: each 50 ms contact pulse adds two; rule 1 moves the element above 12.
        public byte PushCounter;
        public byte ElementWidth;
        public byte ElementHeight;
        public short ElementAnchorRow;
        public short ElementAnchorCol;
        // CMapElem state-2 countdown (005ef2cf): a destroyed element keeps blocking movement and flames
        // until this scene clock, then retires into open ground (server native_scene_lifecycle.go).
        public uint RetireAtMs;
        // Arbitrator clock of the hit that RetireAtMs counts from.
        public uint RetireHitMs;
        public byte Durability;
        public uint MapElementId;
        public int VisualGroundElementId;
        public int VisualSceneElementId;
        public int VisualOverlayElementId;

        public bool IsRetiring => RetireAtMs != 0;

        /// <summary>
        /// Native destination predicate CMapElem+0x2c (server types.go Tile.PlayerPassable).
        /// Cells without a native GridAttr fall back to the any-direction collision summary.
        /// </summary>
        public bool PlayerPassable(BattleDirection dir)
        {
            if (!NativeGridAttrSet) return Collision == CellCollision.Open;
            return (NativeGridAttr & NativeTraversalBit(dir)) != 0;
        }

        /// <summary>
        /// Native source-cell exit query: FUN_005cfc10 ORs the direction with 0x80, which the
        /// layer-zero object evaluates against the reverse direction mask (server types.go Tile.PlayerExitPassable).
        /// Callers only apply it when <see cref="NativeGridAttrSet"/> is true, exactly like movement.go:82.
        /// </summary>
        public bool PlayerExitPassable(BattleDirection dir)
        {
            BattleDirection reverse = OppositeDirection(dir);
            if (NativePlayerExitAttrSet) return (NativePlayerExitAttr & NativeTraversalBit(reverse)) != 0;
            return PlayerPassable(reverse);
        }

        /// <summary>Native flame predicate CMapElem+0x30 (server types.go Tile.FlamePassableIn).</summary>
        public bool FlamePassableIn(BattleDirection dir)
        {
            if (!NativeGridAttrSet) return FlamePassable;
            return (NativeGridAttr & (NativeTraversalBit(dir) << 8)) != 0;
        }

        /// <summary>
        /// Replaces every gameplay field with retired open ground (server: Tile{Kind: CellOpen, FlamePassable: true})
        /// while keeping the ground/overlay visual layers.
        /// </summary>
        public void ClearToOpenGround()
        {
            Collision = CellCollision.Open;
            FlamePassable = true;
            NativeGridAttr = 0;
            NativeGridAttrSet = false;
            NativePlayerExitAttr = 0;
            NativePlayerExitAttrSet = false;
            MapElementOccupied = false;
            Pushable = false;
            PandaPushable = false;
            PushCounter = 0;
            ElementWidth = 0;
            ElementHeight = 0;
            ElementAnchorRow = 0;
            ElementAnchorCol = 0;
            RetireAtMs = 0;
            RetireHitMs = 0;
            Durability = 0;
            MapElementId = 0;
            VisualSceneElementId = 0;
        }

        /// <summary>Native traversal bit (server types.go nativeTraversalBit): Right=8, Up=4, Left=2, Down=1.</summary>
        public static uint NativeTraversalBit(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Right: return 8u;
                case BattleDirection.Up: return 4u;
                case BattleDirection.Left: return 2u;
                case BattleDirection.Down: return 1u;
                default: return 15u;
            }
        }

        public static BattleDirection OppositeDirection(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Up: return BattleDirection.Down;
                case BattleDirection.Down: return BattleDirection.Up;
                case BattleDirection.Left: return BattleDirection.Right;
                case BattleDirection.Right: return BattleDirection.Left;
                default: return BattleDirection.None;
            }
        }
    }

    public sealed class LoadedMapData
    {
        public uint MapId;
        public uint NativeRule;
        public ushort Width;
        public ushort Height;
        public BattleCell[] Cells;
        public List<MapVisualObject> VisualObjects = new List<MapVisualObject>();
        public List<GridCell> HiddenItemCells = new List<GridCell>();
        public List<GridCell> SpawnGroupA = new List<GridCell>();
        public List<GridCell> SpawnGroupB = new List<GridCell>();
        public List<GridCell> ObjectiveCells = new List<GridCell>();

        public BattleCell GetCell(int row, int col)
        {
            if (row < 0 || col < 0 || row >= Height || col >= Width)
                return new BattleCell { Collision = CellCollision.Solid };
            return Cells[row * Width + col];
        }

        public bool InBounds(int row, int col) => row >= 0 && col >= 0 && row < Height && col < Width;

        public LoadedMapData Clone()
        {
            var copy = new LoadedMapData
            {
                MapId = MapId,
                NativeRule = NativeRule,
                Width = Width,
                Height = Height,
                Cells = (BattleCell[])Cells.Clone(),
                VisualObjects = new List<MapVisualObject>(VisualObjects.Count),
                HiddenItemCells = new List<GridCell>(HiddenItemCells),
                SpawnGroupA = new List<GridCell>(SpawnGroupA),
                SpawnGroupB = new List<GridCell>(SpawnGroupB),
                ObjectiveCells = new List<GridCell>(ObjectiveCells)
            };
            for (int i = 0; i < VisualObjects.Count; i++)
                copy.VisualObjects.Add(VisualObjects[i].Clone());
            return copy;
        }
    }

    /// <summary>
    /// Parses QQTang v3/v4 .map binaries and mapElem.py catalogs (mirrors server/internal/game/mapdata).
    /// Visual layers follow exact native .map ordering: Layer 2 = Ground, Layer 1 = Scene/Obstacles, Layer 0 = Overlay/Canopy.
    /// </summary>
    public static class MapDataLoader
    {
        private static readonly Regex ClassRegex = new Regex(@"^class\s+QQTMapElem([0-9]+)\(QQTMapElem\):", RegexOptions.Compiled);
        private static readonly Regex IntRegex = new Regex(@"^(LifeTime|imageID|canMove|canHide)\s*=\s*(-?[0-9]+)\s*$", RegexOptions.Compiled);
        private static readonly Regex SizeRegex = new Regex(@"^size\s*=\s*\(\s*([0-9]+)\s*,\s*([0-9]+)\s*\)\s*$", RegexOptions.Compiled);
        private static readonly Regex OffsetRegex = new Regex(@"^offset\s*=\s*\(\s*(-?[0-9]+)\s*,\s*(-?[0-9]+)\s*\)\s*$", RegexOptions.Compiled);
        private static readonly Regex AttrsRegex = new Regex(@"^GridAttr\s*=\s*\(([^)]*)\)\s*$", RegexOptions.Compiled);
        private static readonly Regex MapDescEntryRegex = new Regex(@"^\s*([0-9]+)\s*:\s*\[.*?['""]([^'""]+\.map)['""]", RegexOptions.Compiled);
        private static readonly Regex MapDescTupleRegex = new Regex(@"^\(\s*([0-9]+)\s*,\s*'[^']+'\s*,\s*'[^']*'\s*,\s*[0-9]+\s*,\s*[0-9]+\s*,\s*[0-9]+\s*,\s*'([^']+\.map)'", RegexOptions.Compiled);

        public static Dictionary<uint, MapElementDef> LoadMapElementsPy(string mapElemPyPath)
        {
            var elements = new Dictionary<uint, MapElementDef>();
            MapElementDef current = null;

            void Commit()
            {
                if (current == null) return;
                int count = Math.Max(1, current.Width * current.Height);
                if (current.GridAttrs.Length == 1 && count > 1)
                {
                    uint val = current.GridAttrs[0];
                    current.GridAttrs = new uint[count];
                    for (int i = 0; i < count; i++) current.GridAttrs[i] = val;
                }
                elements[current.Id] = current;
            }

            foreach (string rawLine in File.ReadLines(mapElemPyPath))
            {
                string line = rawLine.Trim();
                Match m = ClassRegex.Match(line);
                if (m.Success)
                {
                    Commit();
                    current = new MapElementDef { Id = uint.Parse(m.Groups[1].Value) };
                    continue;
                }
                if (current == null) continue;

                m = IntRegex.Match(line);
                if (m.Success)
                {
                    int val = int.Parse(m.Groups[2].Value);
                    switch (m.Groups[1].Value)
                    {
                        case "LifeTime": current.LifeTime = val; break;
                        case "imageID": current.Id = (uint)val; break;
                        case "canMove": if (val >= 0) current.CanMove = (uint)val; break;
                        case "canHide": current.CanHide = val != 0; break;
                    }
                    continue;
                }
                m = SizeRegex.Match(line);
                if (m.Success)
                {
                    current.Width = int.Parse(m.Groups[1].Value);
                    current.Height = int.Parse(m.Groups[2].Value);
                    continue;
                }
                m = OffsetRegex.Match(line);
                if (m.Success)
                {
                    current.OffsetX = int.Parse(m.Groups[1].Value);
                    current.OffsetY = int.Parse(m.Groups[2].Value);
                    continue;
                }
                m = AttrsRegex.Match(line);
                if (m.Success)
                {
                    string[] parts = m.Groups[1].Value.Split(',');
                    var attrs = new List<uint>();
                    foreach (string p in parts)
                    {
                        string t = p.Trim();
                        if (t.Length == 0) continue;
                        attrs.Add(t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                            ? Convert.ToUInt32(t.Substring(2), 16)
                            : uint.Parse(t));
                    }
                    if (attrs.Count > 0) current.GridAttrs = attrs.ToArray();
                }
            }
            Commit();
            return elements;
        }

        public static Dictionary<uint, string> LoadMapFilenamesFromMapDescPy(string mapDescPyPath)
        {
            var result = new Dictionary<uint, string>();
            if (!File.Exists(mapDescPyPath)) return result;

            string text = Qqtang.Core.Protocol.LegacyTextEncoding.DecodeNullTerminated(File.ReadAllBytes(mapDescPyPath));
            uint? currentId = null;
            var idLine = new Regex(@"(?:^|\b)(?:id|mapID|MapID)\s*=\s*([0-9]+)");
            var fileLine = new Regex(@"['""]([A-Za-z0-9_\-]+\.map)['""]");
            foreach (string rawLine in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                Match tm = MapDescTupleRegex.Match(line);
                if (tm.Success)
                {
                    result[uint.Parse(tm.Groups[1].Value)] = tm.Groups[2].Value;
                    continue;
                }
                Match dm = MapDescEntryRegex.Match(line);
                if (dm.Success)
                {
                    result[uint.Parse(dm.Groups[1].Value)] = dm.Groups[2].Value;
                    continue;
                }
                Match im = idLine.Match(line);
                if (im.Success)
                {
                    currentId = uint.Parse(im.Groups[1].Value);
                }
                Match fm = fileLine.Match(line);
                if (fm.Success && currentId.HasValue)
                {
                    result[currentId.Value] = fm.Groups[1].Value;
                    currentId = null;
                }
            }
            return result;
        }

        public static LoadedMapData ParseMapBytes(uint mapId, byte[] mapBytes, Dictionary<uint, MapElementDef> elements)
        {
            if (mapBytes == null || mapBytes.Length < 12)
                throw new InvalidOperationException("Map binary truncated.");

            uint version = ReadUInt32LE(mapBytes, 0);
            uint nativeRule = ReadUInt32LE(mapBytes, 4);
            int headerSize = 12;
            uint width = 15, height = 13;
            if (version == 4)
            {
                if (mapBytes.Length < 20) throw new InvalidOperationException("Map v4 header truncated.");
                headerSize = 20;
                width = ReadUInt32LE(mapBytes, 12);
                height = ReadUInt32LE(mapBytes, 16);
            }
            else if (version != 3)
            {
                throw new InvalidOperationException($"Unsupported map version {version}.");
            }

            int cellCount = (int)(width * height);
            int layerBytes = cellCount * 4;
            if (headerSize + 3 * layerBytes > mapBytes.Length)
                throw new InvalidOperationException("Map layers truncated.");

            var map = new LoadedMapData
            {
                MapId = mapId,
                NativeRule = nativeRule,
                Width = (ushort)width,
                Height = (ushort)height,
                Cells = new BattleCell[cellCount]
            };

            for (int i = 0; i < cellCount; i++)
            {
                // server/internal/game/mapdata/competitive_battlefield.go:215 initial open cell.
                map.Cells[i] = new BattleCell
                {
                    Collision = CellCollision.Open,
                    FlamePassable = true,
                    NativePlayerExitAttr = 15,
                    NativePlayerExitAttrSet = true
                };
            }

            // Read all 3 visual layers (native order: Layer 2 = Ground, Layer 1 = Scene/Obstacles, Layer 0 = Overlay/Canopy)
            // and project layers 0 & 1 for collision (matches server/internal/game/mapdata/competitive_battlefield.go).
            for (int layer = 0; layer < 3; layer++)
            {
                int layerBase = headerSize + layer * layerBytes;
                for (int row = 0; row < height; row++)
                {
                    for (int col = 0; col < width; col++)
                    {
                        int raw = (int)ReadUInt32LE(mapBytes, layerBase + (row * (int)width + col) * 4);
                        int idx = row * (int)width + col;

                        // Negative entries are multi-tile continuation markers; only positive entries create objects.
                        if (raw > 0)
                        {
                            if (layer == 2) map.Cells[idx].VisualGroundElementId = raw;
                            else if (layer == 1) map.Cells[idx].VisualSceneElementId = raw;
                            else map.Cells[idx].VisualOverlayElementId = raw;

                            MapElementDef visDef = null;
                            if (elements != null) elements.TryGetValue((uint)raw, out visDef);
                            bool isBreakable = visDef != null && visDef.LifeTime > 0;
                            bool isPushable = visDef != null && visDef.Width == 1 && visDef.Height == 1 && (visDef.CanMove & 2u) != 0;
                            map.VisualObjects.Add(new MapVisualObject
                            {
                                Layer = layer,
                                ElementId = raw,
                                AnchorRow = row,
                                AnchorCol = col,
                                FootprintWidth = visDef != null ? Math.Max(1, visDef.Width) : 1,
                                FootprintHeight = visDef != null ? Math.Max(1, visDef.Height) : 1,
                                OffsetX = visDef != null ? visDef.OffsetX : 0,
                                OffsetY = visDef != null ? visDef.OffsetY : 0,
                                CanHide = visDef != null && visDef.CanHide,
                                IsBreakable = isBreakable,
                                IsPushable = isPushable
                            });
                        }

                        if (layer >= 2 || raw <= 0) continue;

                        if (elements == null || !elements.TryGetValue((uint)raw, out var def))
                        {
                            // competitive_battlefield.go:243 unknown element: solid anchor cell, no native GridAttr.
                            BattleCell previous = map.Cells[idx];
                            map.Cells[idx] = new BattleCell
                            {
                                Collision = CellCollision.Solid,
                                MapElementOccupied = true,
                                FlamePassable = false,
                                NativePlayerExitAttr = layer == 0 ? 0u : previous.NativePlayerExitAttr,
                                NativePlayerExitAttrSet = true,
                                VisualGroundElementId = previous.VisualGroundElementId,
                                VisualSceneElementId = previous.VisualSceneElementId,
                                VisualOverlayElementId = previous.VisualOverlayElementId
                            };
                            continue;
                        }

                        for (int lr = 0; lr < def.Height; lr++)
                        {
                            for (int lc = 0; lc < def.Width; lc++)
                            {
                                int tr = row + lr, tc = col + lc;
                                if (tr >= height || tc >= width) continue;
                                int tidx = tr * (int)width + tc;
                                uint attr = def.GridAttrs[Math.Min(lr * def.Width + lc, def.GridAttrs.Length - 1)];

                                // FUN_005d839c is last-writer-wins: every footprint cell receives a fresh projection
                                // (competitive_battlefield.go:265). Only the visual layer ids survive.
                                BattleCell previous = map.Cells[tidx];
                                var projected = new BattleCell
                                {
                                    MapElementOccupied = true,
                                    FlamePassable = (attr & 0xF00u) != 0,
                                    NativeGridAttr = attr,
                                    NativeGridAttrSet = true,
                                    NativePlayerExitAttr = layer == 0 ? attr : previous.NativePlayerExitAttr,
                                    NativePlayerExitAttrSet = true,
                                    Collision = CellCollision.Open,
                                    VisualGroundElementId = previous.VisualGroundElementId,
                                    VisualSceneElementId = previous.VisualSceneElementId,
                                    VisualOverlayElementId = previous.VisualOverlayElementId
                                };
                                // LifeTime is independent of traversal: walkable grass may still be destructible.
                                if (def.LifeTime > 0) projected.Durability = (byte)Math.Min(255, def.LifeTime);
                                if ((attr & 0xFu) == 0)
                                    projected.Collision = def.LifeTime > 0 ? CellCollision.Breakable : CellCollision.Solid;
                                // FUN_005d8900 only moves 1x1 elements; normal actors need canMove&2, panda needs LifeTime>=0.
                                bool movableSize = def.Width == 1 && def.Height == 1;
                                bool normalPushable = movableSize && (attr & 0xFu) == 0 && (def.CanMove & 2u) != 0;
                                bool pandaPushable = movableSize && (attr & 0xFu) == 0 && def.LifeTime >= 0;
                                if (normalPushable || pandaPushable || def.LifeTime > 0)
                                {
                                    projected.MapElementId = def.Id;
                                    projected.Pushable = normalPushable;
                                    projected.PandaPushable = pandaPushable;
                                    projected.ElementWidth = (byte)Math.Min(255, Math.Max(1, def.Width));
                                    projected.ElementHeight = (byte)Math.Min(255, Math.Max(1, def.Height));
                                    projected.ElementAnchorRow = (short)row;
                                    projected.ElementAnchorCol = (short)col;
                                }
                                map.Cells[tidx] = projected;
                            }
                        }
                    }
                }
            }

            // Parse trailing tables: wall-item rules, hidden items, spawn A, spawn B, objective cells
            int offset = headerSize + 3 * layerBytes;
            if (offset + 4 <= mapBytes.Length)
            {
                uint ruleCount = ReadUInt32LE(mapBytes, offset);
                offset += 4 + (int)ruleCount * 16;
                map.HiddenItemCells = ParseCellTable(mapBytes, ref offset, width, height);
                map.SpawnGroupA = ParseCellTable(mapBytes, ref offset, width, height);
                map.SpawnGroupB = ParseCellTable(mapBytes, ref offset, width, height);
                map.ObjectiveCells = ParseCellTable(mapBytes, ref offset, width, height);
            }

            return map;
        }

        private static List<GridCell> ParseCellTable(byte[] data, ref int offset, uint width, uint height)
        {
            var list = new List<GridCell>();
            if (offset + 4 > data.Length) return list;
            uint count = ReadUInt32LE(data, offset);
            offset += 4;
            for (uint i = 0; i < count && offset + 4 <= data.Length; i++)
            {
                ushort row = (ushort)(data[offset] | (data[offset + 1] << 8));
                ushort col = (ushort)(data[offset + 2] | (data[offset + 3] << 8));
                offset += 4;
                if (row < height && col < width)
                    list.Add(new GridCell(row, col));
            }
            return list;
        }

        /// <summary>
        /// Fallback classic 15x13 Daoist courtyard arena used when local original .map files are not mounted yet.
        /// </summary>
        public static LoadedMapData BuildFallbackArena(uint mapId = 201)
        {
            const ushort w = 15, h = 13;
            var map = new LoadedMapData
            {
                MapId = mapId,
                NativeRule = 1,
                Width = w,
                Height = h,
                Cells = new BattleCell[w * h]
            };
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++)
                {
                    int idx = r * w + c;
                    int groundId = ((r + c) & 1) == 0 ? 3002 : 3003;
                    map.VisualObjects.Add(new MapVisualObject
                    {
                        Layer = 2,
                        ElementId = groundId,
                        AnchorRow = r,
                        AnchorCol = c
                    });

                    bool solidPillar = (r % 2 == 1) && (c % 2 == 1);
                    bool cornerSafe = (r <= 1 && c <= 1) || (r <= 1 && c >= w - 2) ||
                                      (r >= h - 2 && c <= 1) || (r >= h - 2 && c >= w - 2);
                    bool breakableBox = !solidPillar && !cornerSafe && ((r + c) % 2 == 0);
                    int sceneId = solidPillar ? (((r + c) % 4 == 0) ? 3008 : 3010) : (breakableBox ? (((r + c) % 4 == 0) ? 3015 : 3014) : 0);

                    map.Cells[idx] = new BattleCell
                    {
                        Collision = solidPillar ? CellCollision.Solid : (breakableBox ? CellCollision.Breakable : CellCollision.Open),
                        FlamePassable = !solidPillar,
                        Durability = breakableBox ? (byte)1 : (byte)0,
                        MapElementOccupied = solidPillar || breakableBox,
                        MapElementId = (uint)sceneId,
                        VisualGroundElementId = groundId,
                        VisualSceneElementId = sceneId,
                        NativePlayerExitAttr = 15
                    };
                    if (sceneId > 0)
                    {
                        map.VisualObjects.Add(new MapVisualObject
                        {
                            Layer = 1,
                            ElementId = sceneId,
                            AnchorRow = r,
                            AnchorCol = c,
                            OffsetX = solidPillar ? 3 : 2,
                            OffsetY = solidPillar ? 17 : 10,
                            IsBreakable = breakableBox
                        });
                    }
                    if (breakableBox) map.HiddenItemCells.Add(new GridCell(r, c));
                }
            }
            map.SpawnGroupA.Add(new GridCell(0, 0));
            map.SpawnGroupA.Add(new GridCell(h - 1, w - 1));
            map.SpawnGroupB.Add(new GridCell(0, w - 1));
            map.SpawnGroupB.Add(new GridCell(h - 1, 0));
            return map;
        }

        private static uint ReadUInt32LE(byte[] b, int off) =>
            b[off] | ((uint)b[off + 1] << 8) | ((uint)b[off + 2] << 16) | ((uint)b[off + 3] << 24);
    }
}
