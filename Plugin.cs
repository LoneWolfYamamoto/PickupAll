// Pickup All (PickupAll) 1.2.2
// SharpPluginLoader 2.0.0 plugin for Monster Hunter: World Iceborne, PC, game version 15.23 (build 421810).
//
// Picks up, as soon as the hunter is near: glowing monster drops, tracks, gathering points and items on the ground,
// and insect spots. Each kind can be switched on and off by itself. It uses the game's own pickup code (the same calls
// the hunter's own pickup and track actions make): it never adds items to the pouch by itself and never writes game
// memory directly. Slinger ammo is left to SlingerAutoLoad; carving and every other kind of button prompt are never
// touched.
//   - Gathering points: every gather left is taken at once, one gather after the other in the same frame, only for a
//     fixed list of point classes, checking after each gather that the number of gathers left fell by exactly one.
//     Other points (and glowing drops) give one gather per pickup.
//   - Tracks: each track is taken once.
//   - Insect spots: one pickup per spot; the spot hides itself and comes back later. Animals with other prompts are
//     never touched.
//   - Pouch: before a gather the item the point will really give is checked with the game's own read-only pouch
//     functions, so a full pouch never wastes a gather and the plugin's own pickups normally do not open the game's
//     "replace an item" window. A new kind for the item pouch is taken only while 2 of its slots are free: with auto-crafting on, one
//     gather can add 2 kinds (the crafted item and the rest), and with 1 free slot the window opened for the rest (1.0.1).
//   - Optional link with PouchResetKey (AutoPouchReset, on by default): when that plugin is installed and a pickup is
//     refused because the item pouch is full, PouchResetKey is asked (by reflection, entry point version 1) to put the
//     pouch back to the departure contents, as its key does; that sends the extras to the item box. Without it (or with
//     another entry point version) nothing extra happens and the item is left where it is.
//   - Materials to the item box (AutoSendMaterials, on by default; 1.1.0): when a pickup is refused because the material
//     pouch is full (no free slot, the item at its carry limit, or a take-all that stopped there after taking some),
//     PouchResetKey (1.1.0 or later, method ApiSendMaterials, found the same way) is asked to send the materials of the
//     material pouch to the item box with the game's own code, as the game itself does at the end of a quest.
//     PouchResetKey decides what may go (it keeps appraisal items and its keep list) and does nothing while its own
//     SendMaterials setting is off. PouchResetKey also sends them on its own when the material pouch is nearly full
//     (its SendMaterialsAtFreeSlots); a request held for an item whose full stack became smaller meanwhile is dropped
//     and the refused points are tried again. It is asked at most once every AutoSendMaterialsSeconds and AutoSendMaterialsMaxPerStage
//     times per stage, with the same waits as the reset (not within AutoPouchResetAfterPickSeconds of an own pickup or 2 s of the game's, not while the "replace an item"
//     window is open, and with RespectPickupTiming on only when the hunter's action allows a pickup). A request held
//     only by those waits is kept for 10 s and made as soon as they allow. After every call the refused item is checked
//     again: when the call made no room for it, its refusals do not ask again in that stage; after 3 calls in a row
//     that did nothing, it is not asked again in that stage; after a "log only" answer, not for 30 s.
//   - It works the same alone and with other hunters: no setting and no speed depends on it (1.2.1). One thing is always
//     left alone while other hunters are there: an object the whole team shares (the first hunter to take it uses it up
//     for everyone) is left to the team.
//   - After the goal of a quest is reached or the quest has failed it goes on until the results begin, alone and online. When
//     the hunter stays in the same stage after the quest, it goes on there once the stage has been loaded again (1.2.2).
//   - Logging is off by default (WriteLog). Then the plugin creates no log file or folder of its own.
//
// Where the pickup points come from: the game keeps every object that can show a button prompt in one table and picks
// the prompt to show from it every frame. This plugin reads that table a slice per frame (EntriesPerFrame) and the
// points near the hunter every frame.
//
// Safety: every pointer is read in the same frame it is used; nothing read from game memory is kept to the next frame
// except entry ids and (for tracks) keys that are only compared. Every read goes through ReadProcessMemory, which fails
// instead of crashing on a bad address. The plugin runs only on build 421810, and only when the game code it relies on
// has the expected bytes (checked once at load); otherwise it stays off (or reads only).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Configuration;
using SharpPluginLoader.Core.Entities;

namespace PickupAll
{
    // The author's optional menu mod (ModMenu) reads and changes these settings by reflection, through the plugin's
    // private field _config: keep the field name and the property names.
    public class Config : IConfig
    {
        public string Name { get; set; } = "PickupAll";
        // Format number of this config file (not the mod version).
        public string Version { get; set; } = "3";
        // Master switch.
        public bool Enabled { get; set; } = true;
        // true = only count and write the log, never pick up.
        public bool ReadOnly { get; set; } = false;
        // The kinds to pick up.
        public bool PickDrops { get; set; } = true;        // glowing monster drops, including Wyvern Tears and the like
        public bool PickTracks { get; set; } = true;       // tracks
        public bool PickGathering { get; set; } = true;    // gathering points and items on the ground
        public bool PickInsects { get; set; } = true;      // insect spots (Flashfly, Thunderbug and the like) and a glowing crab
        // Distances (metres, 0.5 - 50) from the hunter, and the largest height difference (metres).
        public float DropRangeMeters { get; set; } = 15f;
        public float TrackRangeMeters { get; set; } = 15f;
        public float GatherRangeMeters { get; set; } = 4f;
        public float InsectRangeMeters { get; set; } = 4f;
        public float MaxHeightMeters { get; set; } = 5f;
        // Take every gather left of a gathering point at once (false = one gather per pickup).
        public bool TakeAllGathers { get; set; } = true;
        // Item numbers never picked up. Empty = everything.
        public List<int> SkipItemIds { get; set; } = new();
        // true = only when the hunter's current action would let the game offer a pickup (not in the middle of an attack).
        public bool RespectPickupTiming { get; set; } = false;
        // Shortest time between two pickups (seconds, 0.02 - 10). The same alone and with other hunters: gathering points
        // and drops are each hunter's own, at most one point is picked per frame, and objects the whole team shares are
        // left to the team.
        public float MinSecondsBetweenPickups { get; set; } = 0.02f;
        // A point that is still switched on after this many pickups in a row is left alone for the rest of the stage.
        public int MaxPicksPerPoint { get; set; } = 5;
        // When a pickup is refused because the item pouch is full, ask PouchResetKey (if it is installed) to put the pouch
        // back to the departure contents (as its key does), which sends the extras to the item box. Nothing happens
        // without PouchResetKey.
        public bool AutoPouchReset { get; set; } = true;
        public float AutoPouchResetSeconds { get; set; } = 10f;   // shortest time between two automatic resets
        // No automatic reset or material request within this time after an own pickup (seconds, 0.1 - 5; 1.2.0, before
        // that 2 s). After the game's own pickup the wait stays 2 s.
        public float AutoPouchResetAfterPickSeconds { get; set; } = 0.3f;
        public int AutoPouchResetMaxPerStage { get; set; } = 30;
        public bool AutoPouchResetChat { get; set; } = true;      // PouchResetKey's chat message after an automatic reset
        // When a pickup is refused because the material pouch is full, ask PouchResetKey (1.1.0 or later, if it is
        // installed) to send the materials to the item box. PouchResetKey's own settings decide what may go; it does
        // nothing while they are off.
        public bool AutoSendMaterials { get; set; } = true;
        public float AutoSendMaterialsSeconds { get; set; } = 3f;    // shortest time between two calls (3 - 600)
        public int AutoSendMaterialsMaxPerStage { get; set; } = 120; // calls per stage at most (1 - 1000)
        public bool AutoSendMaterialsChat { get; set; } = true;      // PouchResetKey's chat line after a call
        // Own log file in the logs folder next to the DLL. Off = no log file or folder is created.
        public bool WriteLog { get; set; } = false;
        // Only with WriteLog on: this key writes every pickup point within DumpRangeMeters to the log (game window in
        // front, Ctrl not held). "" = no key.
        public string DumpKey { get; set; } = "End";
        // Points within this distance (metres, 1 - 100) are counted in the summary line.
        public float RangeMeters { get; set; } = 15f;
        public float DumpRangeMeters { get; set; } = 30f;
        // Table entries read per frame (8 - 512). The table has at most 1500 entries.
        public int EntriesPerFrame { get; set; } = 32;
        public float SummarySeconds { get; set; } = 10f;
        public float HeartbeatSeconds { get; set; } = 120f;
        // Seconds to wait after a stage change or a new player object.
        public float SettleSeconds { get; set; } = 3f;
        // Stage numbers where it works (quests and expeditions: the five regions, Guiding Lands, arenas, special stages).
        public List<int> FieldStages { get; set; } = new() { 101, 102, 103, 104, 105, 106, 107, 108, 109, 201, 202, 203, 403, 405, 409, 412, 413, 415, 416, 417 };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct V3
    {
        public float X, Y, Z;
        public override string ToString() => $"({X:0},{Y:0},{Z:0})";
    }

    // owner unit +0x00 .. +0x16C
    [StructLayout(LayoutKind.Explicit, Size = 0x170)]
    internal struct UnitHead
    {
        [FieldOffset(0x00)] public long Vtable;
        [FieldOffset(0x0C)] public byte StateByte;
        [FieldOffset(0x0C)] public uint State;
        [FieldOffset(0x10)] public uint LineNo;
        [FieldOffset(0x160)] public V3 Pos;
    }

    // pop component, 0x80 bytes
    [StructLayout(LayoutKind.Explicit, Size = 0x80)]
    internal struct Comp
    {
        [FieldOffset(0x00)] public long Vtable;
        [FieldOffset(0x08)] public long Owner;
        [FieldOffset(0x40)] public int Facing;
        [FieldOffset(0x50)] public V3 Pos;
        [FieldOffset(0x70)] public uint Id;
        [FieldOffset(0x74)] public float Angle;
        [FieldOffset(0x78)] public byte Enabled;
        [FieldOffset(0x79)] public byte Near;
    }

    internal enum Cat { Drop = 0, Ammo, Gather, Track, Monster, Other, Insect }

    internal enum Outcome { Picked, Refused, Failed, PouchFull, PouchNoSlot }

    public unsafe class Plugin : IPlugin
    {
        public string Name => "PickupAll";
        public string Author => "LoneWolfYamamoto";
        private const string Ver = "1.2.2";
        private const uint Build421810 = 0x66D13CB6;
        private const int NCat = 7;

        // ---------- game code and data used (offsets from the exe start, build 421810 only) ----------
        private const long RvaPopMgr = 0x500CDA0, RvaPlayerMgr = 0x500ECA0, RvaPad = 0x51C4558, RvaNet = 0x51C46B8, RvaQuest = 0x500ED30;
        private const int EntryBase = 0x40, EntrySize = 0xA0, CountOff = 0x3A9C0, MaxEntries = 0x5DC;
        private const int EOwner = 0x40, EFiller = 0x38, ECategory = 0x80, EKind = 0x88, EId = 0x8C;
        private const int GmComp = 0x480, TraceComp = 0x290, TraceData = 0x260;
        private const uint IdGm000 = 0x6BB98A66, IdGm000_014 = 0x20DC11EB;   // class ids: gathering point base class, glowing drop
        private const long RvaReq2Vtbl = 0x322C010, RvaReq2Kind = 0x2419B0, RvaReq4Vtbl = 0x324F4F0, RvaReq4Kind = 0x2682C0;
        private const long RvaGmFiller = 0xA983B0;                           // fill function of the gathering points' prompt filler
        private const long RvaSetPick = 0x179F920, RvaBeginPick = 0x179F650, RvaEndPick = 0x179FBB0, RvaCancelPick = 0x179F400;
        private const long RvaSetTrace = 0x179FAC0, RvaBeginTrace = 0x179F760, RvaTraceGetEnd = 0x2046D70, RvaCancelTrace = 0x179F470;
        private const long RvaGmHandler = 0x1CF31C0, RvaGmFill = 0x1CF2C10, RvaTraceVtbl = 0x34A8C58;
        private const long RvaGm014Handler = 0x1CF63A0, RvaGm5xxHandler = 0x4EC2F0;
        private const long RvaGui = 0x51C4640, RvaReplaceVtbl = 0x347AE98;
        private const long RvaCanObtain = 0x1897D00, RvaRoom = 0x1897090, RvaCount = 0x1896EC0, RvaPouchKind = 0x1897610;
        private const long RvaUserData = 0x5013950, RvaItemData = 0x5012000, RvaG5012008 = 0x5012008, RvaG5012060 = 0x5012060;
        private const long RvaA032Fill = 0x1BF1AE0, RvaA032Handler = 0x1BF1C70, RvaA041Fill = 0xFC5A00, RvaA041Handler = 0xFC5E10;
        // the gathering point classes whose gathers left are taken at once (vtables; handler and fill are checked too)
        private static readonly (long rva, string name)[] GatherAllVtables =
        {
            (0x3454890, "uGm000"), (0x31F79D8, "uGm000_005"), (0x31F7D30, "uGm000_040"), (0x2F9AB70, "uGm000_211"), (0x2F9C420, "uGm000_500"),
        };
        // item numbers of points that give no item (such points are never picked)
        private static readonly HashSet<int> ItemLess = new() { 0x290, 0x291, 0x292, 0x702, 0xCC, 0x6F5 };

        private static byte[] H(string s) => s.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray();
        // Start bytes of the game code that fixes the memory layout read here. If any of them differ, the plugin stays off.
        private static readonly (string name, long rva, byte[] bytes)[] Anchors =
        {
            ("prompt table: entry count", 0x1A42917, H("48 81 BB C0 A9 03 00 DC 05 00 00")),
            ("prompt table: entry id", 0x1A42EB5, H("8B 4A 70 0F 1F 84 00 00 00 00 00 41 39 88 8C 00 00 00")),
            ("prompt table: kind", 0x1A434C2, H("44 8B 83 88 00 00 00")),
            ("prompt table: owner", 0x1A434FF, H("48 8B 43 40")),
            ("prompt table: filler", 0x1A43516, H("48 8B 4B 38")),
            ("prompt component: on flag", 0x13E6120, H("3A 51 78 74 20 48 8B 41 30 88 51 78")),
            ("gathering point: component", 0x1CEDDDE, H("44 8B 87 20 09 00 00 48 8D 8F 80 04 00 00 8B 97 10 09 00 00 4C 8B CF")),
            ("track: component", 0x205E78F, H("BA 06 00 00 00 48 8D 8B 90 02 00 00 4C 8B CB 44 8D 42 FE")),
            ("track: data", 0x205CD00, H("48 8B 81 60 02 00 00 C3")),
            ("prompt table pointer", 0x13E63C1, H("48 8B 0D D8 69 C2 03")),
        };
        // Start bytes of the game functions that are called (a 5-byte jmp of another mod at the start is accepted), and of
        // the game code whose values the pickup decisions rely on. If any of them differ, nothing is picked up.
        private static readonly (string name, long rva, byte[] bytes)[] Fns =
        {
            ("pickup: set target", RvaSetPick, H("48 83 EC 28 83 B9 34 02 00 00 02 0F 84 83 00 00 00 48 8B 42 08 48 89 81 E8 00 00 00")),
            ("pickup: start", RvaBeginPick, H("40 53 48 83 EC 40 83 B9 34 02 00 00 00 48 8B D9 0F 84 89 00 00 00 48 8B 89 70 01 00 00")),
            ("pickup: end", RvaEndPick, H("40 53 48 83 EC 40 83 B9 34 02 00 00 00 48 8B D9 74 69 48 8B 89 70 01 00 00")),
            ("pickup: cancel", RvaCancelPick, H("40 53 48 83 EC 30 83 B9 34 02 00 00 02 48 8B D9 75 4B")),
            ("prompt filler", RvaGmFiller, H("48 89 5C 24 08 57 48 83 EC 20 48 8B 02 48 8B F9 48 8B CA 48 8B DA FF 50 08 83 F8 03")),
            ("track: set target", RvaSetTrace, H("48 83 EC 28 83 B9 3C 02 00 00 02 74 4C 48 8B 42 08 48 89 81 40 01 00 00")),
            ("track: start", RvaBeginTrace, H("40 53 48 83 EC 40 83 B9 3C 02 00 00 00 48 8B D9 0F 84 89 00 00 00 48 8B 89 A0 01 00 00")),
            ("track: finish", RvaTraceGetEnd, H("40 57 48 83 EC 50 48 8B F9 48 8B 89 E0 7A 00 00 48 85 C9 0F 84 C1 02 00 00")),
            ("track: cancel", RvaCancelTrace, H("40 53 48 83 EC 20 83 B9 3C 02 00 00 02 48 8B D9 75 16")),
            ("kind-2 request", RvaReq2Kind, H("B8 02 00 00 00 C3")),
            ("kind-4 request", RvaReq4Kind, H("B8 04 00 00 00 C3")),
            ("pouch: can obtain", RvaCanObtain, H("40 56 48 83 EC 30 8B F1 81 F9 CC 00 00 00 0F 84 65 01 00 00 81 F9 F5 06")),
            ("pouch: room", RvaRoom, H("89 4C 24 08 53 55 57 41 56 48 83 EC 38 8B DA E8 6C 05 00 00 48 8B 0D A5")),
            ("pouch: count", RvaCount, H("48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 8B DA 8B F1 E8 38 07 00 00")),
            ("pouch: kind", RvaPouchKind, H("40 53 48 83 EC 20 8B D9 85 C9 74 30 83 F9 FF 74 2B 48 8B 0D D8 A9 77 03")),
            ("gathering point: fill request", RvaGmFill, H("48 89 5C 24 10 57 48 83 EC 20 48 8B 02 48 8B D9 48 8B CA 48 8B FA FF 50")),
            ("gathering point: lots", 0x12E25E0, H("40 53 48 83 EC 30 80 B9 E0 00 00 00 00 48 8B DA F2 0F 10 05 58 7B F6 01 4C 8B C1 44 8B 0D 56 7B")),
            ("gathering point: gather (lots)", 0x1CF38F8, H("48 8D 8E C0 0C 00 00 4C 89 BC 24 30 03 00 00 45 33 ED E8 D1 EC 5E FF 48")),
            ("gathering point: gather (gathers left)", 0x1CF3A4C, H("80 BE A0 0D 00 00 00 4C 8B AC 24 40 03 00 00 4C 8B A4 24 78 03 00 00 75 44 83 BE 9C 0D 00 00 00")),
            ("track: finish (can-pick flag)", 0x205CED0, H("48 8B C4 48 89 48 08 41 56 48 83 EC 50 4C 8B F1 48 8B 89 60 02 00 00 48 85 C9 0F 84 AA 02 00 00")),
        };
        // Start bytes of the insect spot code: if any of them differ, only insects are switched off.
        private static readonly (string name, long rva, byte[] bytes)[] InsectAnchors =
        {
            ("uAnimal032 fill", RvaA032Fill, H("48 89 5C 24 08 57 48 83 EC 20 48 8B 02 48 8B F9 48 8B CA 48 8B DA FF 50 08 83 F8 02 75 67 8B 87 10 09 00 00")),
            ("uAnimal032 handler", RvaA032Handler, H("48 89 5C 24 08 57 48 83 EC 20 48 8B 02 48 8B D9 48 8B CA 48 8B FA FF 50 08 83 F8 0E 74 2E 83 F8 24 75 14 48 8B 8B 78 08 00 00 48 85 C9 74 08 48")),
            ("uAnimal032 handler end", 0x1BF1CBC, H("B2 01 48 8B CB E8 3A 6F 13 00 48 8B CB E8 E2 8E 13 00 48 8B 03 48 8B CB FF 90 80 03 00 00 48 8B CB 48 8B 5C 24 30 48 83 C4 20 5F E9 A4 A3 13 00")),
            ("uAnimal041 fill", RvaA041Fill, H("48 89 74 24 10 57 48 83 EC 20 80 B9 3C 26 00 00 00 48 8B FA 48 8B F1 74 53 48 8B 02 48 8B CA FF 50 08 83 F8 02 75 45 8B 86 10 09 00 00 48 89 5C")),
            ("uAnimal041 handler", RvaA041Handler, H("48 89 5C 24 18 48 89 7C 24 20 55 48 8D AC 24 30 FF FF FF 48 81 EC D0 01 00 00 48 8B 02 48 8B D9 48 8B CA 48 8B FA FF 50 08 83 F8 0E 74 10")),
            ("uAnimal041 handler end", 0xFC5F97, H("48 8D 8B 80 04 00 00 C6 83 3C 26 00 00 00 33 D2 E8")),
            ("insect spot: hide", 0x1D2C090, H("40 53 48 83 EC 20 80 B9 B6 11 00 00 00 48 8B D9 0F 85 AA 01 00 00 C6 81 B6 11 00 00 01")),
            ("insect spot: state", 0x1D2B490, H("40 53 48 83 EC 20 48 8B D9 C7 81 18 1B 00 00 04 00 00 00")),
            ("uAnimal032 setup", 0x1BF16F5, H("C7 87 44 09 00 00 01 00 00 00 C7 87 10 09 00 00 07 00 00 00 C7 87 20 09 00 00 02 00 00 00")),
        };

        // Start bytes of the game code the "replace an item" window check follows (only the automatic pouch reset and the
        // sending of materials use it)
        private static readonly (string name, long rva, byte[] bytes)[] GuiAnchors =
        {
            ("replace window: window list", 0x1894D20, H("48 8B 87 78 02 00 00 8B CB 48 8B 34 C8 48 8B CE 48 8B 06 FF 50 20 8B 0D 48 63 79 03 39")),
            ("replace window: open flags", 0x1895195, H("F7 83 98 22 00 00 11 00 00 80 75 19 33 D2 48 8B")),
        };

        private static delegate* unmanaged<nint, nint, void> _fSetPick, _fFill, _fSetTrace;
        private static delegate* unmanaged<nint, void> _fBeginPick, _fEndPick, _fCancelPick, _fBeginTrace, _fTraceGetEnd, _fCancelTrace;
        private static delegate* unmanaged<int, byte> _fCanObtain;
        private static delegate* unmanaged<int, int, int> _fRoom, _fCount;
        private static delegate* unmanaged<int, int> _fPouchKind;

        private Config _config = new();
        private bool _saveBroken;
        private bool _others;      // other hunters are there in this frame (set by PickGate): shared objects are left to the team
        private long _exe, _exeEnd;
        private bool _ok;          // the layout read here is as expected (scan and log)
        private bool _fnOk;        // the called functions are as expected (pick up)
        private bool _insectOk;    // the insect classes are as expected
        private bool _guiOk;       // the replace-window check is possible
        private string _hooked;
        private nint _req;
        private int _vkDump;

        // ---------- safe memory reading ----------
        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
        private static readonly IntPtr Self = new(-1);

        private static bool Plausible(long p) => p >= 0x10000 && p < 0x7FFF_FFFF_0000 && (p & 7) == 0;
        private bool InExe(long p) => p >= _exe && p < _exeEnd;

        private static bool TryRead<T>(long address, out T value) where T : unmanaged
        {
            value = default;
            if (address < 0x10000 || address >= 0x7FFF_FFFF_0000) return false;
            T v;
            if (!ReadProcessMemory(Self, new IntPtr(address), &v, sizeof(T), out var n) || n != sizeof(T)) return false;
            value = v;
            return true;
        }

        private static bool TryReadBytes(long address, byte[] buf, int len)
        {
            if (address < 0x10000 || address >= 0x7FFF_FFFF_0000 || len <= 0 || len > buf.Length) return false;
            fixed (byte* p = buf) return ReadProcessMemory(Self, new IntPtr(address), p, len, out var n) && n == len;
        }

        private static long Ptr(long address) => TryRead(address, out long v) && Plausible(v) ? v : 0;
        private static int I32(long address, int fallback = int.MinValue) => TryRead(address, out int v) ? v : fallback;
        private static uint U32(long address, uint fallback = 0xFFFFFFFF) => TryRead(address, out uint v) ? v : fallback;
        private static ulong U64(long address, ulong fallback = ulong.MaxValue) => TryRead(address, out ulong v) ? v : fallback;
        private static byte U8(long address, byte fallback = 0xFF) => TryRead(address, out byte v) ? v : fallback;
        private static float F32(long address, float fallback = float.NaN) => TryRead(address, out float v) ? v : fallback;
        private static int BI(byte[] b, int off) => BitConverter.ToInt32(b, off);
        private static uint BU(byte[] b, int off) => BitConverter.ToUInt32(b, off);
        private static float BF(byte[] b, int off) => BitConverter.ToSingle(b, off);
        private static long BL(byte[] b, int off) => BitConverter.ToInt64(b, off);
        private static ulong BQ(byte[] b, int off) => BitConverter.ToUInt64(b, off);

        // a NUL-terminated ASCII name (class names), read 16 bytes at a time so that the read never runs far past it
        private static string Ascii(long p, int max = 80)
        {
            if (p < 0x10000 || p >= 0x7FFF_FFFF_0000) return null;
            var sb = new StringBuilder();
            var part = new byte[16];
            for (int chunk = 0; chunk < max; chunk += 16)
            {
                if (!TryReadBytes(p + chunk, part, 16)) return null;
                for (int i = 0; i < 16; i++)
                {
                    byte ch = part[i];
                    if (ch == 0) return sb.Length >= 2 ? sb.ToString() : null;
                    if (ch < 0x20 || ch > 0x7E) return null;
                    sb.Append((char)ch);
                }
            }
            return null; // no end within max
        }

        // ---------- own log ----------
        private readonly object _logLock = new();
        private StreamWriter _w;
        private string _logPath;

        private void OpenLog()
        {
            lock (_logLock)
            {
                if (_w != null) return;
                try
                {
                    var exe = Process.GetCurrentProcess().MainModule?.FileName;
                    var root = exe != null ? Path.GetDirectoryName(exe) : Environment.CurrentDirectory;
                    var dir = Path.Combine(root, "nativePC", "plugins", "CSharp", "PickupAll", "logs");
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, $"PickupAll_{DateTime.Now:yyyy-MM-dd_HHmmss}.log");
                    var fs = new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                }
                catch (Exception e) { _w = null; Log.Warn($"[PickupAll] could not open its own log file: {e.Message}"); }
            }
        }

        private void Write(string s)
        {
            lock (_logLock)
            {
                try { _w?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); } catch { }
            }
        }

        // ---------- load / unload ----------
        public PluginData Initialize() => new PluginData();

        public void OnImGuiFreeRender() => EmbeddedModMenu.EmbeddedMenu.Draw();

        public void OnLoad()
        {
            EmbeddedModMenu.EmbeddedMenu.Attach(this);
            try
            {
                bool readOk = true;
                try
                {
                    _config = ConfigManager.GetConfig<Config>(this) ?? new Config();
                    if (_config.Version != "3")
                    {
                        _config.Version = "3";
                    }
                }
                catch (Exception e)
                {
                    readOk = false;
                    _config = new Config();
                    _saveBroken = true;
                    Log.Warn($"[PickupAll] could not read the config, using defaults and NOT overwriting the file: {e.Message}");
                }
                if (readOk)
                {
                    // writes the file with every field (a file without some of them gets them with their defaults)
                    try { ConfigManager.SaveConfig<Config>(this); }
                    catch (Exception e)
                    {
                        _saveBroken = true;
                        Log.Warn($"[PickupAll] could not write PickupAll.json (read-only or locked?), the values read are used: {e.Message}");
                    }
                }
                var c = _config;
                c.FieldStages ??= new Config().FieldStages;
                c.SkipItemIds ??= new List<int>();
                c.DropRangeMeters = Math.Clamp(c.DropRangeMeters, 0.5f, 50f);
                c.TrackRangeMeters = Math.Clamp(c.TrackRangeMeters, 0.5f, 50f);
                c.GatherRangeMeters = Math.Clamp(c.GatherRangeMeters, 0.5f, 50f);
                c.InsectRangeMeters = Math.Clamp(c.InsectRangeMeters, 0.5f, 50f);
                c.MaxHeightMeters = Math.Clamp(c.MaxHeightMeters, 0.5f, 50f);
                c.MinSecondsBetweenPickups = Math.Clamp(c.MinSecondsBetweenPickups, 0.02f, 10f);
                c.MaxPicksPerPoint = Math.Clamp(c.MaxPicksPerPoint, 1, 100);
                c.RangeMeters = Math.Clamp(c.RangeMeters, 1f, 100f);
                c.DumpRangeMeters = Math.Clamp(c.DumpRangeMeters, 1f, 200f);
                c.EntriesPerFrame = Math.Clamp(c.EntriesPerFrame, 8, 512);
                c.SummarySeconds = Math.Clamp(c.SummarySeconds, 1f, 600f);
                c.HeartbeatSeconds = Math.Clamp(c.HeartbeatSeconds, 10f, 3600f);
                c.SettleSeconds = Math.Clamp(c.SettleSeconds, 0.5f, 30f);
                c.AutoPouchResetSeconds = Math.Clamp(c.AutoPouchResetSeconds, 3f, 600f);
                c.AutoPouchResetMaxPerStage = Math.Clamp(c.AutoPouchResetMaxPerStage, 1, 1000);
                c.AutoPouchResetAfterPickSeconds = Math.Clamp(c.AutoPouchResetAfterPickSeconds, 0.1f, 5f);
                c.AutoSendMaterialsSeconds = Math.Clamp(c.AutoSendMaterialsSeconds, 3f, 600f);
                c.AutoSendMaterialsMaxPerStage = Math.Clamp(c.AutoSendMaterialsMaxPerStage, 1, 1000);
                if (c.WriteLog) OpenLog();
                _cfgGuard = new ConfigGuard(BeforeConfigUnload);
                _vkDump = c.WriteLog ? ParseKey(c.DumpKey) : 0;   // the dump goes to the log only
                CheckGame();
                if (_fnOk && _req == 0)
                {
                    _req = Marshal.AllocHGlobal(0x28);
                    NativeMemory.Clear((void*)_req, 0x28);
                }
                var msg = $"loaded {Ver}: on={c.Enabled}, read only={c.ReadOnly}, drops={c.PickDrops} ({c.DropRangeMeters:0.#} m), tracks={c.PickTracks} ({c.TrackRangeMeters:0.#} m), " +
                          $"gathering={c.PickGathering} ({c.GatherRangeMeters:0.#} m, all gathers {c.TakeAllGathers}), insects={c.PickInsects} ({c.InsectRangeMeters:0.#} m), height {c.MaxHeightMeters:0.#} m, " +
                          $"skip items [{string.Join(",", c.SkipItemIds)}], shortest time between pickups {c.MinSecondsBetweenPickups:0.0##} s, respect pickup timing={c.RespectPickupTiming}, " +
                          $"auto pouch reset={c.AutoPouchReset} (every {c.AutoPouchResetSeconds:0} s at most, {c.AutoPouchResetMaxPerStage} per stage, not within {c.AutoPouchResetAfterPickSeconds:0.0#} s of an own pickup or 2 s of the game's), " +
                          $"auto send materials={c.AutoSendMaterials} (every {c.AutoSendMaterialsSeconds:0} s at most, {c.AutoSendMaterialsMaxPerStage} per stage, chat {c.AutoSendMaterialsChat}), " +
                          $"dump key={(_vkDump != 0 ? c.DumpKey : "off")} (vk 0x{_vkDump:X}), entries per frame {c.EntriesPerFrame}, exe=0x{_exe:X}, " +
                          $"layout {(_ok ? "as expected" : "NOT as expected: nothing is read")}, functions {(_fnOk ? (_hooked == null ? "as expected" : "as expected, hooked by another mod: " + _hooked) : "NOT as expected: nothing is picked up")}, " +
                          $"insects {(_insectOk ? "as expected" : "NOT as expected: insects are not picked up")}, log={_logPath ?? "off"}";
                Log.Info("[PickupAll] " + msg);
                Write(msg);
            }
            catch (Exception e)
            {
                _ok = _fnOk = _insectOk = false;
                Log.Error($"[PickupAll] load error, plugin stays off: {e}");
                Write($"load error, plugin stays off: {e}");
            }
        }

        private bool CheckBytes((string name, long rva, byte[] bytes)[] list, List<string> hooked)
        {
            foreach (var (name, rva, bytes) in list)
            {
                var got = new byte[bytes.Length];
                if (!TryReadBytes(_exe + rva, got, got.Length)) { Write($"{name}: exe+0x{rva:X} could not be read"); return false; }
                if (got.AsSpan().SequenceEqual(bytes)) continue;
                // another mod may hook a function with a 5-byte "jmp rel32" at its start (OneTouchGathering does this, for
                // example). The rest is unchanged and the game's own calls go through that hook too.
                bool jmpHook = bytes.Length > 6 && got[0] == 0xE9 && got.AsSpan(5).SequenceEqual(bytes.AsSpan(5));
                if (!jmpHook) { Write($"{name}: exe+0x{rva:X} is {BitConverter.ToString(got)}, not as expected"); return false; }
                long target = _exe + rva + 5 + BitConverter.ToInt32(got, 1);
                hooked.Add($"{name} (jmp to 0x{target:X})");
            }
            return true;
        }

        private void CheckGame()
        {
            long exe = 0, end = 0;
            try
            {
                var m = Process.GetCurrentProcess().MainModule;
                if (m != null) { exe = m.BaseAddress.ToInt64(); end = exe + m.ModuleMemorySize; }
            }
            catch { exe = 0; }
            CheckGameAt(exe, end);
        }

        // the checks of CheckGame, for the exe range given
        private void CheckGameAt(long exe, long exeEnd)
        {
            _ok = _fnOk = _insectOk = false;
            _exe = exe;
            _exeEnd = exeEnd;
            uint stamp = 0;
            if (_exe != 0 && TryRead(_exe + 0x3C, out int lfanew) && lfanew > 0 && lfanew < 0x1000 && TryRead(_exe + lfanew + 8, out uint ts)) stamp = ts;
            if (stamp != Build421810) { Write($"exe timestamp 0x{stamp:X8} is not build 421810: off"); return; }
            var hooked = new List<string>();
            if (!CheckBytes(Anchors, hooked)) { Write("layout not as expected: off"); return; }
            _ok = true;
            if (!CheckBytes(Fns, hooked)) { Write("called functions not as expected: read only"); return; }
            if (!TryRead(_exe + RvaReq2Vtbl + 8, out long s2) || s2 != _exe + RvaReq2Kind || !TryRead(_exe + RvaReq4Vtbl + 8, out long s4) || s4 != _exe + RvaReq4Kind)
            { Write("request vtables not as expected: read only"); return; }
            if (hooked.Count > 0) { _hooked = string.Join(", ", hooked); Write($"hooked by another mod (calls go through that hook, as the game's own calls do): {_hooked}"); }
            _fSetPick = (delegate* unmanaged<nint, nint, void>)(_exe + RvaSetPick);
            _fBeginPick = (delegate* unmanaged<nint, void>)(_exe + RvaBeginPick);
            _fEndPick = (delegate* unmanaged<nint, void>)(_exe + RvaEndPick);
            _fCancelPick = (delegate* unmanaged<nint, void>)(_exe + RvaCancelPick);
            _fFill = (delegate* unmanaged<nint, nint, void>)(_exe + RvaGmFiller);
            _fSetTrace = (delegate* unmanaged<nint, nint, void>)(_exe + RvaSetTrace);
            _fBeginTrace = (delegate* unmanaged<nint, void>)(_exe + RvaBeginTrace);
            _fTraceGetEnd = (delegate* unmanaged<nint, void>)(_exe + RvaTraceGetEnd);
            _fCancelTrace = (delegate* unmanaged<nint, void>)(_exe + RvaCancelTrace);
            _fCanObtain = (delegate* unmanaged<int, byte>)(_exe + RvaCanObtain);
            _fRoom = (delegate* unmanaged<int, int, int>)(_exe + RvaRoom);
            _fCount = (delegate* unmanaged<int, int, int>)(_exe + RvaCount);
            _fPouchKind = (delegate* unmanaged<int, int>)(_exe + RvaPouchKind);
            _fnOk = true;
            var ih = new List<string>();
            _insectOk = CheckBytes(InsectAnchors, ih);
            _guiOk = CheckBytes(GuiAnchors, ih) && TryRead(_exe + RvaReplaceVtbl, out long rv) && InExe(rv);
            if (!_insectOk) Write("insect classes not as expected: insects are not picked up");
        }

        // SharpPluginLoader saves the cached config typed as IConfig when it unloads the plugin (Name and Version only).
        // It disposes the plugin's IDisposable fields first, so this guard saves the full file and takes it out of the cache.
        private sealed class ConfigGuard : IDisposable
        {
            private Action _a;
            public ConfigGuard(Action a) { _a = a; }
            public void Dispose() { var a = _a; _a = null; try { a?.Invoke(); } catch { } }
        }

        private ConfigGuard _cfgGuard;
        private volatile bool _unloading;

        private void BeforeConfigUnload()
        {
            if (_unloading) return;
            _unloading = true;
            try { if (!_saveBroken) ConfigManager.SaveConfig<Config>(this); }
            catch (Exception e) { Write($"last save of PickupAll.json failed: {e.Message}"); }
            try
            {
                var f = typeof(ConfigManager).GetField("Configs", BindingFlags.NonPublic | BindingFlags.Static);
                if (f?.GetValue(null) is IDictionary d)
                {
                    var key = Author + ":" + Name;
                    if (d.Contains(key)) d.Remove(key);
                }
            }
            catch { }
        }

        public void OnUnload()
        {
            EmbeddedModMenu.EmbeddedMenu.Detach();
            try
            {
                try { _cfgGuard?.Dispose(); } catch { }
                _ok = _fnOk = _insectOk = false;
                var r = _req;
                _req = 0;
                if (r != 0) { try { Marshal.FreeHGlobal(r); } catch { } }
                Write($"unload. pickups this session: drops {_picked[(int)Cat.Drop]}, gathering {_picked[(int)Cat.Gather]} ({_lotsTaken} gathers), tracks {_picked[(int)Cat.Track]}, insects {_picked[(int)Cat.Insect]}");
                lock (_logLock)
                {
                    try { _w?.Dispose(); } catch { }
                    _w = null;
                }
            }
            catch (Exception e)
            {
                try { Log.Warn($"[PickupAll] unload error: {e.GetType().Name}: {e.Message}"); } catch { }
            }
        }

        // ---------- keys ----------
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static bool GameInFront()
        {
            var w = GetForegroundWindow();
            if (w == IntPtr.Zero) return false;
            GetWindowThreadProcessId(w, out var pid);
            return pid == (uint)Environment.ProcessId;
        }

        private static int ParseKey(string s)
        {
            s = (s ?? "").Trim();
            var named = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D, ["Home"] = 0x24, ["End"] = 0x23,
                ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Pause"] = 0x13,
            };
            if (named.TryGetValue(s, out var v)) return v;
            // only plain ASCII letters and digits are accepted (no other scripts or full-width digits)
            if (s.Length >= 2 && s.Length <= 3 && (s[0] == 'F' || s[0] == 'f') && s.Skip(1).All(AsciiDigit) && int.TryParse(s.Substring(1), out var f) && f >= 1 && f <= 12) return 0x6F + f;
            if (s.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && s.Length == 7 && AsciiDigit(s[6])) return 0x60 + (s[6] - '0');
            if (s.Length == 1 && ((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= 'a' && s[0] <= 'z') || AsciiDigit(s[0]))) return char.ToUpperInvariant(s[0]);
            return 0;
        }

        private static bool AsciiDigit(char c) => c >= '0' && c <= '9';

        private bool _dumpWas;
        private static bool Edge(int vk, bool front, ref bool was)
        {
            // not while Ctrl is held: SteamAutoPress switches with Ctrl+End
            bool down = vk != 0 && front && (GetAsyncKeyState(vk) & 0x8000) != 0 && (GetAsyncKeyState(0x11) & 0x8000) == 0;
            bool edge = down && !was;
            was = down;
            return edge;
        }

        // ---------- stage / player tracking ----------
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double Now => _clock.Elapsed.TotalSeconds;
        private int _stage = -2;
        private long _lastPlayer;
        private double _stageAt, _playerAt, _nextStageRead;
        private bool _questEnding;

        private long AreaPtr()
        {
            try { return SingletonManager.GetSingleton("sMhArea")?.Instance ?? 0; } catch { return 0; }
        }

        private void TrackStage(double now, long pl)
        {
            if (now >= _nextStageRead)
            {
                _nextStageRead = now + 0.25;
                long a = AreaPtr();
                int s = a != 0 ? I32(a + 0xD328, -1) : -1;
                if (s != _stage)
                {
                    bool field = _config.FieldStages != null && _config.FieldStages.Contains(s);
                    Write($"stage {_stage} -> {s}{(s > 0 && !field ? " (not in FieldStages: nothing done here)" : "")}");
                    _stage = s;
                    _stageAt = now;
                    _questEnding = false;
                    NewStage();
                }
            }
            if (pl != _lastPlayer)
            {
                _lastPlayer = pl;
                _playerAt = now;
                NewStage();
            }
        }

        // ---------- the quest (reads only) ----------
        // Followed once per frame by the game's own numbers, not by the quest events of SharpPluginLoader: of a goal or a failure it tells only
        // online, and it tells of everything just before the game changes its numbers. The events only go to the log.
        //   sQuest +0x54, the state: 0 none, 1 accepted, 2 running, 3 and 4 goal reached, 5 failed, 6 abandoned, 7 returned from
        //   sQuest +0x38, the phase: 2 running, 4 the count-down after the end, more than 4 the results
        // The goal or a failure alone does not end anything: the hunter can walk about until the count-down is over. A quest is over here when its
        // results begin and when it is abandoned, returned from or left. Then nothing more is picked up until another stage or a new quest, or
        // until the same stage is loaded again without a quest (the hunter stayed there).
        private int _questState = -1, _questId = -1;   // as in the last frame, -1 = not read yet
        private bool _loadsAgain;                      // the same stage is loaded again after a quest

        private void FollowQuest(double now)
        {
            long q = Ptr(_exe + RvaQuest);
            if (q == 0 || !TryRead(q + 0x54, out int state) || !TryRead(q + 0x38, out int phase) || !TryRead(q + 0x4C, out int id)) return;
            if (state >= 0 && state <= 7 && (state == 0 || id != -1))   // (a state without a number: the game is accepting the quest just now)
            {
                bool left = _questState >= 2 && (state < 2 || id != _questId);
                bool entered = state >= 2 && _questState >= 0 && (left || _questState < 2 || (state == 2 && _questState > 2));
                bool ended = state > 2 && (entered || _questState == 2);
                if (left) { _questEnding = true; Write($"quest {_questId} is left: nothing more is picked up in this stage"); }
                if (entered && _questEnding) WorkAgain(now, $"quest {id} begins");
                if (ended)
                {
                    if (state >= 6) _questEnding = true;
                    Write($"quest {id}: {(state >= 6 ? "given up or returned from: nothing more is picked up in this stage" : state == 5 ? "failed" : "goal reached")}");
                }
                _questState = state;
                _questId = id;
            }
            if (state > 2 && phase > 4 && !_questEnding)
            {
                _questEnding = true;
                Write($"the results of quest {id} begin: nothing more is picked up in this stage");
            }

            if (!_questEnding && !_loadsAgain) return;
            bool loads = SameStageLoads();
            if (_questEnding && loads && state < 2)
            {
                _loadsAgain = true;
                WorkAgain(now, "the same stage is loaded again after the quest");
            }
            if (loads && _loadsAgain) _stageAt = now;   // SettleSeconds count from the end of the loading
            else if (now - _stageAt >= _config.SettleSeconds) _loadsAgain = false;
        }

        private void WorkAgain(double now, string why)
        {
            _questEnding = false;
            _stageAt = now;
            NewStage();
            Write($"{why}: things are picked up again");
        }

        // The stage in which the hunter is gets loaded again. Its number stays the same: the change is pending for one frame, after that one of
        // the areas is not loaded for some seconds.
        private bool SameStageLoads()
        {
            long a = AreaPtr();
            int s = a != 0 ? I32(a + 0xD328, -1) : -1;
            if (s <= 0 || s != _stage || I32(a + 0xD320, -1) != s) return false;
            if (U8(a + 0xD330, 0) != 0) return true;
            int areas = Math.Min(8, I32(a + 0x803C, 0));
            for (int i = 0; i < areas; i++)
            {
                long ar = Ptr(a + 0x8048 + i * 8L);
                if (ar != 0 && U8(ar + 0x38, 1) == 0) return true;
            }
            return false;
        }

        private void NewStage()
        {
            _cursor = 0;
            _pass = new PassStats();
            _classSeen.Clear();
            _lastSummaryText = null;
            _recent.Clear();
            _pickCount.Clear();
            _runStart.Clear();
            _refusedSeen.Clear();
            _blocked.Clear();
            _tracksTaken.Clear();
            _watch.Clear();
            _near.Clear();
            _leftSeen.Clear();
            _pickedIds.Clear();
            _leftLogged = 0;
            _resetsThisStage = 0;
            _resetUseless.Clear();
            _resetForItem = -1;
            _matCalls = 0;
            _matNulls = 0;
            _matStopped = false;
            _matPendOn = false;
            _matWaiting.Clear();
            _matNoHelp.Clear();
            _matLogOnlyUntil = -1000;
            _partialKind = -1;
            _flagCount = _w != null ? new FlagCount() : null;
        }

        // null = may scan, otherwise why not (all reads)
        private string Gate(long pl, double now)
        {
            var c = _config;
            if (pl == 0) return "no main player";
            if ((U8(pl + 0xC, 0) & 0xE) == 0) return "player not active";
            long a = AreaPtr();
            if (a == 0) return "no sMhArea";
            if (U8(a + 0xD330) != 0 || U8(a + 0xD2E8) != 0 || U8(a + 0xD314) != 0 || !TryRead(a + 0x8040, out long jump) || jump != 0)
                return "stage change pending";
            int cur = I32(a + 0xD328, -1);
            if (I32(a + 0xD334, -2) != cur) return "stage just changed";
            if (U8(a + 0xD2EA) != 0) return "town";
            if (!c.FieldStages.Contains(cur)) return $"stage {cur} not in FieldStages";
            int areas = I32(a + 0x803C, -1);
            if (areas < 1 || areas > 8) return $"area count {areas}";
            for (int i = 0; i < areas; i++)
            {
                long ar = Ptr(a + 0x8048 + i * 8L);
                if (ar == 0 || U8(ar + 0x38, 0) == 0) return "area still loading";
            }
            if (now - _stageAt < c.SettleSeconds || now - _playerAt < c.SettleSeconds) return "settling";
            return null;
        }

        // The gates of the pickup itself (all reads), checked once per frame before the slice is read.
        // null = may pick up; otherwise why not. trackOk: the game would also take a track request now.
        private string PickGate(long pl, double now, out bool trackOk)
        {
            var c = _config;
            trackOk = false;
            if (c.ReadOnly) return "read only";
            if (!_fnOk || _req == 0) return "functions not as expected";
            if (!c.PickDrops && !c.PickTracks && !c.PickGathering && !c.PickInsects) return "every kind off";
            if (_questEnding) return "quest ended";
            if (now - _lastPickAt < c.MinSecondsBetweenPickups) return "too soon";
            long sp = Ptr(_exe + RvaPlayerMgr);
            if (sp == 0) return "no sPlayer";
            // other hunters: one in the stage, or more than one member in the quest session. Used only to leave the objects
            // the whole team shares to the team; when the session cannot be read, they are left alone too.
            bool others = false;
            for (int i = 0; i < 24 && !others; i++)
            {
                long p = Ptr(sp + 0x58 + i * 0x740L);
                if (p != 0 && p != pl && (U8(p + 0xC, 0) & 0xE) != 0) others = true;
            }
            if (!others)
            {
                long net = Ptr(_exe + RvaNet);
                long s0 = net != 0 ? Ptr(net + 0x258) : 0;
                long db0 = s0 != 0 ? Ptr(s0 + 0x10) : 0;
                if (db0 != 0 && (U8(db0 + 0xBFF0, 0) & 1) != 0)
                {
                    var flags = new byte[16 * 0x130];
                    if (!TryReadBytes(db0 + 0x66D0, flags, flags.Length)) others = true;
                    else
                    {
                        int members = 0;
                        for (int i = 0; i < 16; i++) if (flags[i * 0x130] != 0) members++;
                        others = members > 1;
                    }
                }
            }
            _others = others;
            // the game's own conditions for taking a pickup request (read only)
            if (!(F32(sp + 0xB008, 1f) <= 0f)) return "pickups blocked (sPlayer+0xB008)";
            bool onlyKind2 = F32(sp + 0xB00C, 0f) > 0f;   // then the game takes kind 2 only
            long pad = Ptr(_exe + RvaPad);
            if (pad == 0) return "no pad object";
            if ((U32(pad + 0xE68) & 2) != 0 || (U32(pad + 0xE88) & 2) != 0) return "input locked (menu?)";
            if ((U32(pl + 0x8954) & 0x7000) != 0) return "pickups blocked (pl+0x8954)";
            if (Ptr(pl + 0x14F8) == 0) return "no action controller (not the main player?)";
            for (int k = 0; k < 5; k++) if (I32(pl + 0x7B70 + k * 4, 2) == 2) { _gameBusyAt = now; return "a pickup is running"; }
            if (now - _gameBusyAt < 0.5) return "the game's own pickup just ran";
            long hp = Ptr(pl + 0x7630);
            if (hp == 0 || !(F32(hp + 0x64, 0f) > 0f)) return "hunter down";
            if (Ptr(pl + 0x7948) != pl) return "pop controller owner differs";
            trackOk = !onlyKind2;
            return null;
        }

        // ---------- classes of owners (data inside the exe only) ----------
        private sealed class ClassInfo
        {
            public long Vtable;
            public string Name = "?";
            public string Chain = "?";
            public uint Size;
            public bool Gm, Gm014, Trace, Enemy, Player, Animal;
            public bool KnownCode;        // a gathering point class that uses the common pickup code (handler and fill)
            public bool Shared;           // one object for the whole team (uGm000_254/_255)
            public bool GatherAll;        // in the allow-list for taking every gather at once
            public bool TraceExact;       // uReactTrace with the expected vtable
            public int Insect;            // 32 = uAnimal032, 41 = uAnimal041 (with the expected fill and handler), 0 = no
            public int CompOff = -1;      // offset of the pop component in the owner, -1 = not known
            public bool CompSearched;
        }

        private readonly Dictionary<long, ClassInfo> _classes = new();

        private long DtiOf(long vt)
        {
            if (!TryRead(vt + 0x20, out long fn) || !InExe(fn)) return 0;
            var b = new byte[8];
            if (!TryReadBytes(fn, b, 8) || b[0] != 0x48 || b[1] != 0x8D || b[2] != 0x05 || b[7] != 0xC3) return 0;
            long dti = fn + 7 + BitConverter.ToInt32(b, 3);
            return InExe(dti) ? dti : 0;
        }

        private ClassInfo ClassOf(long vt)
        {
            if (_classes.TryGetValue(vt, out var ci)) return ci;
            ci = new ClassInfo { Vtable = vt };
            long dti = DtiOf(vt);
            if (dti != 0)
            {
                ci.Size = (U32(dti + 0x30, 0) & 0x7FFFFF) << 2;
                var names = new List<string>();
                long d = dti;
                for (int i = 0; d != 0 && i < 24; i++)
                {
                    uint id = U32(d + 0x34, 0);
                    string n = TryRead(d + 8, out long np) ? Ascii(np) : null;
                    names.Add(n ?? $"id{id:X8}");
                    if (i == 0 && id == IdGm000_014) ci.Gm014 = true;
                    if (id == IdGm000) ci.Gm = true;
                    if (n == "uReactTrace") ci.Trace = true;
                    if (n == "uEnemy") ci.Enemy = true;
                    if (n == "uPlayer") ci.Player = true;
                    if (n == "uGmAnimal") ci.Animal = true;
                    d = TryRead(d + 0x20, out long parent) && InExe(parent) ? parent : 0;
                }
                ci.Name = names.Count > 0 ? names[0] : "?";
                ci.Chain = string.Join("<", names);
            }
            long fill = TryRead(vt + 0x1F8, out long f1) ? f1 : 0, handler = TryRead(vt + 0xA0, out long h1) ? h1 : 0;
            if (ci.Gm)
            {
                ci.CompOff = GmComp;
                // the common pickup code: the base fill and the base handler (or one of the two known wrappers that call
                // the base handler first). Classes with their own pickup code are not picked.
                ci.KnownCode = fill == _exe + RvaGmFill &&
                               (handler == _exe + RvaGmHandler || handler == _exe + RvaGm014Handler || handler == _exe + RvaGm5xxHandler);
                ci.Shared = ci.Name == "uGm000_254" || ci.Name == "uGm000_255";
                foreach (var (rva, name) in GatherAllVtables)
                    if (vt == _exe + rva && ci.Name == name && fill == _exe + RvaGmFill && handler == _exe + RvaGmHandler) ci.GatherAll = true;
            }
            else if (ci.Trace)
            {
                ci.CompOff = TraceComp;
                ci.TraceExact = vt == _exe + RvaTraceVtbl;
            }
            else if (ci.Animal)
            {
                if (ci.Name == "uAnimal032" && fill == _exe + RvaA032Fill && handler == _exe + RvaA032Handler) ci.Insect = 32;
                else if (ci.Name == "uAnimal041" && fill == _exe + RvaA041Fill && handler == _exe + RvaA041Handler) ci.Insect = 41;
                if (ci.Insect != 0) ci.CompOff = GmComp;
            }
            if (_classes.Count < 4096) _classes[vt] = ci;
            return ci;
        }

        // ---------- one entry, read in this frame ----------
        private sealed class Point
        {
            public int Index, Kind, Category;
            public uint Id;
            public long Owner, Filler;
            public ClassInfo Cls;
            public UnitHead Head;
            public bool CompOk;
            public Comp Comp;
            public V3 Pos;           // component position when the component is known, else the owner's +0x160
            public float Dist, Dy;
            public Cat Cat;
            public int Enabled = -1; // -1 = not known
            public string Extra;     // class values for the dump
            // gathering point and drop values (read only for points near enough)
            public bool GmRead;
            public int Bfc, Item, Count, DropType = -1, Ammo, Sub;
            public uint F92C, F930, E14, F8D8, D98, D9C;
            public ulong D88, D90;
            public long DA8;
            public byte DA0, Shoot, TimerOn;
            public int LotItem, LotCount;
            public float Elapsed, Limit;
            // insect values
            public bool InsectRead;
            public int Ec, Var, I1B18;
            public byte B11B6, B263C;
        }

        // the values of one gathering point or drop, read as one block
        private sealed class GmState
        {
            public byte StateByte, Ammo, Sub, DA0, Shoot, TimerOn;
            public int Bfc, Item, Count, DropType = -1, LotItem, LotCount;
            public uint F92C, F930, E14, F8D8, D98, D9C;
            public ulong D88, D90;
            public long DA8;
            public float Elapsed, Limit;
        }

        private readonly byte[] _gmBlk = new byte[0x1120 - 0x280];

        private bool ReadGm(long gm, bool is014, GmState s)
        {
            int len = (is014 ? 0x1120 : 0xE20) - 0x280;
            if (!TryReadBytes(gm + 0x280, _gmBlk, len)) return false;
            int g(int o) => BI(_gmBlk, o - 0x280);
            uint gu(int o) => BU(_gmBlk, o - 0x280);
            s.StateByte = U8(gm + 0xC, 0);
            s.Ammo = _gmBlk[0x281 - 0x280];
            s.Sub = _gmBlk[0x282 - 0x280];
            s.F8D8 = gu(0x8D8);
            s.F92C = gu(0x92C); s.F930 = gu(0x930); s.Bfc = g(0xBFC);
            s.D88 = BQ(_gmBlk, 0xD88 - 0x280); s.D90 = BQ(_gmBlk, 0xD90 - 0x280);
            s.D98 = gu(0xD98); s.D9C = gu(0xD9C); s.DA0 = _gmBlk[0xDA0 - 0x280]; s.DA8 = BL(_gmBlk, 0xDA8 - 0x280);
            s.Item = g(0xDD0); s.Count = g(0xDD8); s.E14 = gu(0xE14);
            s.LotItem = 0; s.LotCount = 0;
            if (s.D88 <= 15) { s.LotItem = g(0xCC8 + 12 * (int)s.D88); s.LotCount = g(0xCC8 + 12 * (int)s.D88 + 4); }
            if (is014)
            {
                s.DropType = g(0x10C8);
                s.Shoot = _gmBlk[0x10F4 - 0x280];
                s.TimerOn = _gmBlk[0x10E8 - 0x280];
                s.Elapsed = BF(_gmBlk, 0x10E0 - 0x280);
                s.Limit = BF(_gmBlk, 0x10E4 - 0x280);
            }
            return true;
        }

        // The item the next consume will give: the head lot when it is valid, else the fixed item gm+0xDD0.
        // -1 = cannot be known (an infinite point that draws at consume).
        private static int ItemGiven(GmState s)
        {
            if (s.DA0 == 0 && s.D90 > 0 && s.D88 <= 15 && s.LotItem != 0 && s.LotCount > 0) return s.LotItem;
            if (s.DA0 != 0 && s.DA8 != 0) return -1;
            return s.Item;
        }

        private readonly GmState _gs = new();

        private bool ReadPoint(byte[] tbl, int off, int index, V3 pp, bool wantExtra, out Point p)
        {
            p = new Point
            {
                Index = index,
                Filler = BL(tbl, off + EFiller),
                Owner = BL(tbl, off + EOwner),
                Category = BI(tbl, off + ECategory),
                Kind = BI(tbl, off + EKind),
                Id = BU(tbl, off + EId),
            };
            if (!Plausible(p.Owner)) return false;                       // 0 = the owner is gone
            if (!TryRead(p.Owner, out UnitHead h)) return false;
            if ((h.StateByte & 0xE) == 0 || !InExe(h.Vtable)) return false;
            p.Head = h;
            p.Cls = ClassOf(h.Vtable);
            p.Pos = h.Pos;
            if (p.Cls.CompOff >= 0 && TryRead(p.Owner + p.Cls.CompOff, out Comp cp) && cp.Owner == p.Owner && cp.Id == p.Id)
            {
                p.CompOk = true;
                p.Comp = cp;
                p.Enabled = cp.Enabled;
                if (!(cp.Pos.X == 0 && cp.Pos.Y == 0 && cp.Pos.Z == 0)) p.Pos = cp.Pos;
            }
            float dx = p.Pos.X - pp.X, dy = p.Pos.Y - pp.Y, dz = p.Pos.Z - pp.Z;
            p.Dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz) / 100f;
            p.Dy = dy / 100f;
            p.Cat = Classify(p, wantExtra || p.Dist <= _nearMeters + NearMargin, wantExtra);   // the near band too
            return true;
        }

        private float _nearMeters = 15f;   // max of RangeMeters and the pickup ranges (set every frame)

        // Which kind of pickup point. The class values are read only for points near enough to count or pick.
        private Cat Classify(Point p, bool near, bool wantExtra)
        {
            var ci = p.Cls;
            if (ci.Trace) { if (wantExtra) p.Extra = TraceText(p.Owner); return Cat.Track; }
            if (ci.Enemy) return Cat.Monster;
            if (ci.Insect != 0)
            {
                if (p.Kind != 2 || p.Category != 7) return Cat.Other;
                if (near)
                {
                    p.InsectRead = true;
                    p.Bfc = I32(p.Owner + 0xBFC, -1);
                    if (ci.Insect == 32)
                    {
                        p.Ec = I32(p.Owner + 0x1AF0, -1); p.Var = I32(p.Owner + 0x1AF4, -1);
                        p.B11B6 = U8(p.Owner + 0x11B6); p.I1B18 = I32(p.Owner + 0x1B18, -1);
                    }
                    else p.B263C = U8(p.Owner + 0x263C, 0);
                    if (wantExtra)
                        p.Extra = ci.Insect == 32 ? $"insect: ec {p.Ec} variant {p.Var} BFC {p.Bfc} 11B6 {p.B11B6} 1B18 {p.I1B18} state u32 0x{p.Head.State:X}"
                                                  : $"crab: 263C {p.B263C} BFC {p.Bfc} state u32 0x{p.Head.State:X}";
                }
                return Cat.Insect;
            }
            if (!ci.Gm) return Cat.Other;
            if (!near) return ci.Gm014 ? Cat.Drop : Cat.Gather;  // not read: counted by class only
            if (!ReadGm(p.Owner, ci.Gm014, _gs)) return ci.Gm014 ? Cat.Drop : Cat.Gather;
            var s = _gs;
            p.GmRead = true;
            p.Ammo = s.Ammo; p.Sub = s.Sub; p.Bfc = s.Bfc; p.Item = s.Item; p.Count = s.Count;
            p.F92C = s.F92C; p.F930 = s.F930; p.E14 = s.E14; p.F8D8 = s.F8D8;
            p.D88 = s.D88; p.D90 = s.D90; p.D98 = s.D98; p.D9C = s.D9C; p.DA0 = s.DA0; p.DA8 = s.DA8;
            p.LotItem = s.LotItem; p.LotCount = s.LotCount;
            p.DropType = s.DropType; p.Shoot = s.Shoot; p.TimerOn = s.TimerOn; p.Elapsed = s.Elapsed; p.Limit = s.Limit;
            if (wantExtra)
            {
                var sb = new StringBuilder();
                sb.Append($"gm: ammo {s.Ammo} sub {s.Sub} BFC {s.Bfc} 930 {s.F930:X} 92C {s.F92C:X} E14 {s.E14:X} 8D8 {s.F8D8:X} ");
                sb.Append($"item {s.Item} count {s.Count} gathers left {s.D9C}/{s.D98} lots {s.D90} head {s.D88} (item {s.LotItem} x{s.LotCount}) infinite {s.DA0} table 0x{s.DA8:X} gives {ItemGiven(s)}");
                if (ci.Gm014)
                    sb.Append($" | 014: drop {s.DropType} shoot {s.Shoot} timer {(s.TimerOn != 0 ? "on" : "off")} {s.Elapsed:0.0}/{s.Limit:0.0}");
                p.Extra = sb.ToString();
            }
            if (s.Ammo == 1) return Cat.Ammo;
            if (ci.Gm014) return Cat.Drop;
            return Cat.Gather;
        }

        private string TraceText(long unit)
        {
            long info = Ptr(unit + TraceData);
            if (info == 0) return "trace: no data (+0x260 = 0)";
            var b = new byte[0xB0];
            if (!TryReadBytes(info, b, b.Length)) return $"trace: data 0x{info:X} unreadable";
            long r68 = BL(b, 0x68), r8 = BL(b, 0x8);
            return $"trace: data +0x08 {(r8 == unit ? "= unit" : $"0x{r8:X}")} +0x34 {BI(b, 0x34)} +0x38 {b[0x38]} +0x50 0x{BL(b, 0x50):X} +0x68 0x{r68:X}{(Plausible(r68) ? $" (bit0 of +0x60: {U8(r68 + 0x60, 0xFF) & 1})" : "")} " +
                   $"+0x88 {BI(b, 0x88)} +0x8C {BI(b, 0x8C)} +0xA4 {BU(b, 0xA4):X} +0xA8 {BU(b, 0xA8):X} (can pick {((BU(b, 0xA8) & 3) == 3 ? "yes" : "no")})";
        }

        // ---------- log only (WriteLog on): the values of a gathering point or drop, and the points with the drawing flag ----------
        private const uint DrawFlag = 0x2000;   // in +0x92C: set by the game for drawing (see Refusal)

        // the values the decision was made with (p was read before any pickup of this frame); "" for other kinds and without a log
        private string GmText(Point p, string head)
        {
            if (_w == null || !p.GmRead || (p.Cat != Cat.Gather && p.Cat != Cat.Drop)) return "";
            return $" | {head}: item {p.Item} x{p.Count}, lot item {p.LotItem} x{p.LotCount}, sub 0x{p.Sub:X}, 8D8 {p.F8D8:X}, gathers left {p.D9C}/{p.D98}, " +
                   $"infinite {p.DA0}, BFC {p.Bfc}, E14 {p.E14:X}, 92C {p.F92C:X}, pos {p.Pos}";
        }

        // every gathering point, drop and slinger ammo object of the stage is read once, during the first full pass
        private sealed class FlagCount
        {
            public int Points, Flagged, FlaggedOn, Ammo, AmmoFlagged, Unread;
            public readonly Dictionary<string, int> Items = new();
        }
        private FlagCount _flagCount;                                  // null = no log, or already written in this stage
        private readonly SortedDictionary<int, int> _flagPicked = new();   // item -> pickups from points with the flag (session)

        private void CountFlag(Point p)
        {
            var f = _flagCount;
            var s = _gs;
            if (!ReadGm(p.Owner, p.Cls.Gm014, s)) { f.Unread++; return; }
            bool flag = (s.F92C & DrawFlag) != 0;
            f.Points++;
            if (s.Ammo == 1) { f.Ammo++; if (flag) f.AmmoFlagged++; }
            if (!flag) return;
            f.Flagged++;
            if (p.Enabled > 0) f.FlaggedOn++;
            string key = s.Ammo == 1 ? $"{p.Cls.Name} slinger ammo type {BI(_gmBlk, 0xDC0 - 0x280)}" : $"{p.Cls.Name} item {ItemGiven(s)}";
            f.Items[key] = (f.Items.TryGetValue(key, out var n) ? n : 0) + 1;
        }

        private void WriteFlagCount()
        {
            var f = _flagCount;
            _flagCount = null;
            Write($"drawing flag (92C 0x2000) in stage {_stage}: {f.Flagged} of {f.Points} gathering points, drops and slinger ammo have it, {f.FlaggedOn} of them switched on" +
                  $"{(f.Items.Count > 0 ? " [" + string.Join(", ", f.Items.OrderByDescending(kv => kv.Value).Take(20).Select(kv => $"{kv.Key} x{kv.Value}")) + "]" : "")}; " +
                  $"slinger ammo {f.Ammo}, {f.AmmoFlagged} with it{(f.Unread > 0 ? $"; {f.Unread} not readable" : "")}");
        }

        // ---------- the pickup decision (reads only) ----------
        // null = pick it now; "" = not a candidate at all (wrong kind, switched off, out of range, taken); otherwise why not.
        // the pickup range of a kind, -1 when the kind is switched off. The menu mod may change the ranges while the game
        // runs: they are used as they are, within 0.5 - 50 m.
        private float RangeOf(Cat cat)
        {
            var c = _config;
            float range;
            switch (cat)
            {
                case Cat.Drop: if (!c.PickDrops) return -1; range = c.DropRangeMeters; break;
                case Cat.Gather: if (!c.PickGathering) return -1; range = c.GatherRangeMeters; break;
                case Cat.Track: if (!c.PickTracks) return -1; range = c.TrackRangeMeters; break;
                case Cat.Insect: if (!c.PickInsects || !_insectOk) return -1; range = c.InsectRangeMeters; break;
                default: return -1;
            }
            return Math.Clamp(range, 0.5f, 50f);
        }

        private string Refusal(Point p, long pl, bool trackOk)
        {
            var c = _config;
            float range = RangeOf(p.Cat);
            if (range < 0) return "";
            if (p.Dist > range || Math.Abs(p.Dy) > Math.Clamp(c.MaxHeightMeters, 0.5f, 50f)) return "";
            if (_blocked.Contains(p.Id)) return "";
            if (_recent.TryGetValue(p.Id, out var until) && Now < until) return "";
            if (p.Cat == Cat.Track) return TrackRefusal(p, pl, trackOk);
            if (p.Cat == Cat.Insect) return InsectRefusal(p);

            // drops, gathering points, items
            if (p.Head.State != 8) return $"owner state {p.Head.State}";
            if (!p.CompOk) return "component not matched";
            if (p.Comp.Enabled == 0)                 // switched off by the game (taken, empty, not ready): the game shows no prompt either
            {
                _pickCount.Remove(p.Id);
                return "";
            }
            if (p.Kind != 2) return $"gimmick of kind {p.Kind}";
            if (!p.Cls.KnownCode) return "a class with its own pickup code";
            if (p.Cls.Shared && _others) return "shared object: left to the team";
            if (!p.GmRead) return "values not read";
            if ((p.F92C & 0x800) != 0) return "removed (92C 0x800)";
            // 92C 0x2000 (DrawFlag) is no reason to refuse: the game sets it for drawing, from the materials of the point's
            // model, and its own prompt and pickup code do not test it. Up to 1.2.0 such points were left where they are.
            if (p.Bfc == 1) return "taken (BFC 1)";
            if (p.DA0 != 0) return "a point that never runs out (infinite): not picked automatically";
            if (p.D9C == 0) return "no gathers left (D9C 0)";
            if ((p.E14 & 0x2000) != 0) return "no consume (E14 0x2000)";
            if ((p.E14 & 0x10) != 0) return "already being picked (E14 0x10)";
            if (ItemLess.Contains(p.Item) || p.F8D8 == 0x84) return $"a point that gives no item (item {p.Item}, 8D8 {p.F8D8:X})";
            if (c.SkipItemIds.Count > 0)
            {
                int given = p.DA0 == 0 && p.D90 > 0 && p.D88 <= 15 && p.LotItem != 0 && p.LotCount > 0 ? p.LotItem : p.Item;
                if (c.SkipItemIds.Contains(given)) return $"item {given} in SkipItemIds";
            }
            if (p.Cat == Cat.Drop)
            {
                if (p.Shoot != 0) return "still flying";
                if (p.DropType == 3) return "slinger pile";
                if (p.TimerOn != 0 && p.Limit > 0 && p.Elapsed >= p.Limit - 0.5f) return "about to vanish";
            }
            long fv = Plausible(p.Filler) ? Ptr(p.Filler) : 0;
            if (fv == 0 || !InExe(fv) || !TryRead(fv + 0x10, out long fill) || fill != _exe + RvaGmFiller)
                return $"unknown filler (vtable 0x{fv:X})";
            return null;
        }

        private string TrackRefusal(Point p, long pl, bool trackOk)
        {
            var c = _config;
            if (!p.Cls.TraceExact) return "track of an unknown class";
            if (p.Kind != 4) return $"track of kind {p.Kind}";
            if ((p.Head.StateByte & 0xE) == 0) return "track not alive";
            long info = Ptr(p.Owner + TraceData);
            if (info == 0) return "";                                     // taken: the data is gone
            if (Ptr(info + 0x08) != p.Owner) return "track data does not belong to the unit";
            uint a8 = U32(info + 0xA8, 0);
            if ((a8 & 3) != 3) return "";                                 // taken (bit 1 cleared when a track is taken) or not active
            var key = (p.Owner, info, (long)U64(info + 0x50, 0));
            if (_tracksTaken.Contains(key)) return "";
            if (!trackOk) return "the game takes only kind-2 requests now (sPlayer+0xB00C)";
            if (p.Filler != 0) return "track with a filler (unknown kind)";
            if (I32(pl + 0x7B7C, 1) != 0) return "the game has chosen a track for the hunter";
            int st88 = I32(info + 0x88, -1), st8c = I32(info + 0x8C, -1);
            // the game's own conditions for a track request
            if (st88 == 1) return "track data +0x88 = 1";
            long r68 = Ptr(info + 0x68);
            if (r68 != 0 && (U8(r68 + 0xC, 0) & 0xE) != 0 && (U8(r68 + 0x60, 0) & 1) != 0 && st88 == 2) return "track data +0x68 set and +0x88 = 2";
            if (((U32(pl + 0x8948, 0) >> 5) & 1) != 0 && AnyBuff(Ptr(pl + 0x7D20)) && st8c != 1) return "track: weapon state (bit 5 path)";
            if (c.RespectPickupTiming && ((U32(pl + 0x8948, 0) >> 5) & 1) == 0 && !(TryRead(Ptr(pl + 0x14F8) + 0x4E08, out ulong n4) && n4 > 0 && n4 <= 10))
                return "the current action does not allow a track";
            return null;
        }

        private string InsectRefusal(Point p)
        {
            if (p.Kind != 2 || p.Category != 7) return "";
            if ((p.Head.StateByte & 0xE) == 0) return "";
            if (!p.CompOk) return "component not matched";
            if (p.Comp.Enabled == 0) return "";
            if (!p.InsectRead) return "values not read";
            if (p.Cls.Insect == 32)
            {
                if (p.Ec != 32) return $"insect: ec {p.Ec}";
                if (p.Var < 1 || p.Var > 5) return $"insect: variant {p.Var} (gives nothing)";
                if (p.Bfc != 0 || p.B11B6 != 0 || p.I1B18 == 4 || p.I1B18 == 5) return "";   // hidden or just taken
            }
            else if (p.B263C == 0) return "";                                                // the crab is not glowing
            long fv = Plausible(p.Filler) ? Ptr(p.Filler) : 0;
            if (fv == 0 || !InExe(fv) || !TryRead(fv + 0x10, out long fill) || fill != _exe + RvaGmFiller)
                return $"unknown filler (vtable 0x{fv:X})";
            return null;
        }

        private static bool AnyBuff(long blk) => blk != 0 && (U8(blk + 0x660, 1) | U8(blk + 0x661, 1) | U8(blk + 0x662, 1)) != 0;

        // The game's own test whether the hunter's current action allows a pickup (reads only). With RespectPickupTiming off
        // only the first part (pl+0x8948 bit 5 set) is tested; the action's transitions are not.
        private bool PickupTimingOk(long pl, int category, out string why)
        {
            long b = Ptr(pl + 0x7D20);
            bool catFree(int k) => k == 8 || ((k - 2) & ~6) != 0;
            if (((U32(pl + 0x8948, 0) >> 5) & 1) != 0)
            {
                bool blocked = AnyBuff(b) && !catFree(category);
                why = blocked ? "blocked (bit 5 path)" : "ok (bit 5 path)";
                return !blocked;
            }
            if (!_config.RespectPickupTiming) { why = "not checked"; return true; }
            long ctl = Ptr(pl + 0x14F8);
            if (ctl == 0) { why = "no action controller"; return false; }
            if (!TryRead(ctl + 0x4E60, out ulong n) || n == 0 || n > 10) { why = $"no pickup transition in the current action (n={n})"; return false; }
            for (ulong i = 0; i < n; i++)
            {
                long t = Ptr(ctl + 0x4E10 + (long)i * 8);
                if (t == 0) continue;
                int k = I32(t + 0x38, -1);
                long tp = Ptr(t + 0x10);
                if (tp == 0) continue;
                bool okK = k == 8 || k == category;
                bool okW = U8(t + 0x3D, 0) != 0 || (U32(tp + 0x893C) & 8) == 0;
                long b2 = Ptr(tp + 0x7D20);
                if (b2 == 0) continue;
                bool okB = !AnyBuff(b2) || catFree(k);
                if (okK && okW && okB) { why = $"ok (transition {i + 1}/{n}, kind {k})"; return true; }
            }
            why = $"the current action does not allow a pickup ({n} transitions, category {category})";
            return false;
        }

        // ---------- the pouch (the game's own read-only functions) ----------
        private bool PouchReady()
        {
            long ud = Ptr(_exe + RvaUserData);
            if (ud == 0) return false;
            int slot = I32(ud + 0xA0, -1);
            if (slot < 0 || slot > 2) return false;
            return Ptr(_exe + RvaItemData) != 0 && Ptr(_exe + RvaG5012008) != 0 && Ptr(_exe + RvaG5012060) != 0;
        }

        private bool ItemInList(int item)
        {
            long tbl = Ptr(_exe + RvaItemData);
            return tbl != 0 && item >= 0 && (uint)item < U32(tbl + 0xB8, 0);
        }

        private long ItemEntry(int item)
        {
            long tbl = Ptr(_exe + RvaItemData);
            if (tbl == 0 || item < 0 || (uint)item >= U32(tbl + 0xB8, 0)) return 0;
            long arr = Ptr(tbl + 0xC8);
            return arr == 0 ? 0 : Ptr(arr + 8L * item);
        }

        // Ok, or why the pouch cannot take the item now. kind: 0 item, 1 ammo, 2 material, 3 fixed, 4 tools, 6 decoration.
        private Outcome PouchCheck(int item, int need, out int kind, out string text)
        {
            kind = -1;
            text = null;
            if (!PouchReady()) { text = "pouch functions not ready"; return Outcome.Refused; }
            // the item number must be inside the game's item list (the same test as ItemEntry) before any game function
            // gets it; otherwise the item is taken as not obtainable
            if (!ItemInList(item)) { text = $"item {item} cannot be obtained (not in the game's item list)"; return Outcome.Refused; }
            kind = _fPouchKind(item);
            int have = _fCount(item, 0);
            if (_fCanObtain(item) == 0)
            {
                long e = ItemEntry(item);
                text = $"item {item} at its carry limit (pouch kind {kind}, have {have}, limit {(e != 0 ? (sbyte)U8(e + 0x12, 0) : -1)})";
                return Outcome.PouchFull;
            }
            // a stack that cannot take the whole lot would lose the rest (the lot is used up)
            if (have > 0 && need > 0)
            {
                int room = _fRoom(item, 0);
                if (room < need) { text = $"item {item}: room for {room} more, the gather gives {need} (pouch kind {kind}, have {have})"; return Outcome.PouchFull; }
            }
            long en = ItemEntry(item);
            int type = en != 0 ? I32(en + 0xC, -1) : -1;
            if (have == 0 && _fRoom(item, 0) == 0 && kind >= 0 && kind <= 3 && type != 2 && type != 5)
            {
                text = $"no free pouch slot for item {item} (pouch kind {kind})";
                return Outcome.PouchNoSlot;
            }
            // 1.0.1: a new kind for the item pouch needs 2 free slots. With auto-crafting on, one gather can add 2 kinds
            // (the crafted item and the rest of the gathered one); with only 1 slot free the crafted item takes it and the
            // game opens the replace-an-item window for the rest.
            if (have == 0 && kind == 0 && type != 2 && type != 5)
            {
                int free = FreeItemSlots();
                if (free >= 0 && free < 2)
                {
                    text = $"only {free} free item pouch slot(s) for new item {item}: a gather can add 2 kinds (auto-craft), 2 are kept free (pouch kind {kind})";
                    return Outcome.PouchNoSlot;
                }
            }
            return Outcome.Picked;   // = may be picked
        }

        // Empty slots of the item pouch (save data of the current save slot +0x38080, 24 slots of 16 bytes: vtable, id,
        // count; id 0 = empty), or -1 when it cannot be read (then the 2-slot rule above is skipped).
        private const long ItemPouchOff = 0x38080;
        private const int ItemPouchSlots = 24;
        private static long _userDataSize;
        private int FreeItemSlots()
        {
            try
            {
                long ud = Ptr(_exe + RvaUserData);
                if (ud == 0) return -1;
                int slot = I32(ud + 0xA0, -1);
                if (slot < 0 || slot > 2) return -1;
                if (_userDataSize <= 0x40000)   // only a valid size is kept (tried again until found)
                {
                    long size = MtDti.Find("cUserData")?.Size ?? 0;
                    if (size <= 0x40000) return -1;
                    _userDataSize = size;
                }
                long b = Ptr(ud + 0xA8);
                if (b == 0) return -1;
                long p = b + slot * _userDataSize + ItemPouchOff;
                int free = 0;
                for (int i = 0; i < ItemPouchSlots; i++)
                {
                    int id = I32(p + 16L * i + 8, int.MinValue);
                    if (id == int.MinValue || id < 0 || id > 0xFFFF) return -1;   // not a pouch slot
                    if (id == 0) free++;
                }
                return free;
            }
            catch { return -1; }
        }

        // ---------- the pickup (game code, game thread, the same frame the point was read) ----------
        private readonly Dictionary<uint, double> _recent = new();   // entry id -> time until which it is left alone
        private readonly Dictionary<uint, int> _pickCount = new();   // entry id -> pickups in a row while it stayed on
        private readonly Dictionary<uint, int> _runStart = new();    // entry id -> gathers left at the first pickup of the run
        private int _lastStartLeft;                                   // gathers left before the last PickGm
        private readonly HashSet<uint> _blocked = new();             // entry ids left alone for the rest of the stage
        private readonly HashSet<uint> _refusedSeen = new();         // entry ids written as "not picked" in this stage
        private readonly HashSet<(long, long, long)> _tracksTaken = new();   // (unit, data, stamp) of tracks already picked
        private readonly int[] _picked = new int[NCat];
        private int _lotsTaken;
        private double _lastPickAt = -100, _gameBusyAt = -100;
        private int _lastItem, _lastKind;                             // the item and pouch kind of the last pouch refusal
        private int _lastCat;                                         // the request category of the last pouch refusal

        private void FillRequest(long filler, long gm)
        {
            NativeMemory.Clear((void*)_req, 0x28);
            *(long*)(_req + 0x00) = _exe + RvaReq2Vtbl;
            *(long*)(_req + 0x08) = gm;
            *(int*)(_req + 0x10) = 0x21;
            *(int*)(_req + 0x14) = 0x1F;
            *(int*)(_req + 0x18) = 8;
            // the point's own filler fills in the rest, as when the game shows the prompt
            _fFill((nint)filler, _req);
        }

        // Set the target, start and end the pickup with the request in _req. null = done, else why not (state cleaned up).
        private string OneLot(long pl, long gm, bool checkPrepared)
        {
            long pop = pl + 0x7940;
            if (I32(pl + 0x7B74, 2) == 2) return "a pickup is already running";   // state 1 = the game only shows a prompt
            _fSetPick((nint)pop, _req);
            int st = I32(pl + 0x7B74, -1);
            if (st != 1 || Ptr(pl + 0x7A28) != gm || Ptr(pl + 0x7AB0) != gm) return $"the pickup target was not set (state {st})";
            _fBeginPick((nint)pop);
            st = I32(pl + 0x7B74, -1);
            if (st != 2) return $"the pickup did not start (state {st})";
            if (checkPrepared && (U32(gm + 0xE14, 0) & 0x10) == 0)
            {
                _fCancelPick((nint)pop);
                return $"the point did not take the start message (E14 {U32(gm + 0xE14):X}); cancelled, state now {I32(pl + 0x7B74, -1)}";
            }
            _fEndPick((nint)pop);
            st = I32(pl + 0x7B74, -1);
            if (st != 0)
            {
                _fCancelPick((nint)pop);
                return $"the pickup did not end (state {st}); cancelled, state now {I32(pl + 0x7B74, -1)}";
            }
            return null;
        }

        // drops, gathering points, items. Takes every gather left at once for the listed classes.
        private Outcome PickGm(long pl, Point p, out string result)
        {
            long gm = p.Owner;
            var s = _gs;
            if (!ReadGm(gm, p.Cls.Gm014, s)) { result = "values not readable"; return Outcome.Failed; }
            // take every gather left at once only when every check holds; otherwise one gather
            string notAll = null;
            if (!_config.TakeAllGathers || p.Cat != Cat.Gather) notAll = "one per pickup";
            else if (!p.Cls.GatherAll) notAll = $"class {p.Cls.Name} not in the take-all list";
            else if ((s.E14 & 0x4) == 0 || (s.E14 & 0x2612) != 0) notAll = $"E14 {s.E14:X}";
            else if (s.Sub == 0x3B) notAll = "kill-on-pick point (sub 0x3B)";
            else if (s.D9C < 1 || s.D9C > 16 || s.D88 > 15) notAll = $"gathers left {s.D9C}, head {s.D88}";
            else if (s.DA8 != 0 ? s.D90 != s.D9C : (s.Item == 0 || s.Count == 0)) notAll = $"lots {s.D90} vs gathers left {s.D9C}, item {s.Item} x{s.Count}";
            int n = notAll == null ? (int)s.D9C : 1;
            uint startLeft = s.D9C;
            _lastStartLeft = (int)Math.Min(startLeft, 100u);
            int taken = 0, countItem = 0, countBefore = 0;       // countItem: log only, the first item given
            string stop = null, firstReq = null;
            _partialKind = -1;
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                {
                    if (!ReadGm(gm, p.Cls.Gm014, s)) { stop = "values not readable"; break; }
                    if ((s.StateByte & 0xE) == 0 || s.Bfc != 0 || (s.E14 & 4) == 0 || (s.E14 & 0x10) != 0) { stop = $"point changed (BFC {s.Bfc}, E14 {s.E14:X})"; break; }
                }
                FillRequest(p.Filler, gm);
                int reqItem = *(int*)(_req + 0x1C), reqCount = *(int*)(_req + 0x20), reqCat = *(int*)(_req + 0x18);
                byte cannot = *(byte*)(_req + 0x24);
                if (i == 0) firstReq = $"request category {reqCat} item {reqItem} count {reqCount}";
                if (*(long*)(_req + 0x08) != gm) { stop = "request target changed by the filler"; break; }
                if (notAll == null && (U32(gm + 0xE14, 0) & 0x400) != 0)
                {
                    if (i == 0) n = 1; else { stop = "treasure hint point"; break; }   // one gather only
                }
                int item = ItemGiven(s);
                if (item <= 0) item = reqItem;
                if (item <= 0) { stop = "no item to give"; if (i == 0) { result = $"{stop} ({firstReq})"; return Outcome.Refused; } break; }
                if (_config.SkipItemIds.Contains(item)) { stop = $"item {item} in SkipItemIds"; if (i == 0) { result = stop; return Outcome.Refused; } break; }
                if (cannot != 0)
                {
                    var po0 = PouchCheck(reqItem > 0 ? reqItem : item, 0, out int k0, out string t0);
                    stop = $"the game says it cannot be taken now ({firstReq}){(t0 != null ? ": " + t0 : "")}";
                    if (i == 0) { _lastItem = reqItem > 0 ? reqItem : item; _lastKind = k0; _lastCat = reqCat; result = stop; return po0 == Outcome.PouchFull || po0 == Outcome.PouchNoSlot ? po0 : Outcome.Refused; }
                    // a take-all stopped by the pouch after taking some (returned as Picked; see JudgeAndPick)
                    if (po0 == Outcome.PouchFull || po0 == Outcome.PouchNoSlot) { _partialItem = reqItem > 0 ? reqItem : item; _partialKind = k0; _partialWhy = po0; _partialCat = reqCat; }
                    break;
                }
                int need = s.DA0 == 0 && s.D90 > 0 && s.D88 <= 15 && s.LotItem != 0 && s.LotCount > 0 ? s.LotCount : (s.Count > 0 ? s.Count : reqCount);
                var po = PouchCheck(item, need, out int kind, out string text);
                if (po != Outcome.Picked)
                {
                    stop = text;
                    if (i == 0) { _lastItem = item; _lastKind = kind; _lastCat = reqCat; result = text; return po; }
                    // a take-all stopped by the pouch after taking some (returned as Picked; see JudgeAndPick)
                    if (po == Outcome.PouchFull || po == Outcome.PouchNoSlot) { _partialItem = item; _partialKind = kind; _partialWhy = po; _partialCat = reqCat; }
                    break;
                }
                if (!PickupTimingOk(pl, reqCat, out var timing)) { stop = timing; if (i == 0) { result = timing; return Outcome.Refused; } break; }
                uint before = s.D9C;
                if (i == 0 && _w != null) { countItem = item; countBefore = _fCount(item, 0); }   // the pouch check above passed
                string why = OneLot(pl, gm, true);
                if (why != null) { stop = why; if (i == 0) { result = why; return Outcome.Failed; } break; }
                taken++;
                uint after = U32(gm + 0xD9C, 0xFFFFFFFF);
                if (after != before - 1) { stop = $"gathers left went {before} -> {after}"; break; }
                if (after == 0 || I32(gm + 0xBFC, 0) != 0 || (U32(gm + 0xE14, 0) & 4) == 0) break;
            }
            _lotsTaken += taken;
            uint left = U32(gm + 0xD9C, 0xFFFFFFFF);
            result = $"{firstReq}; took {taken} of {startLeft} gather(s){(notAll != null ? $" (one at a time: {notAll})" : "")}{(stop != null ? $", stopped: {stop}" : "")}; " +
                     $"point now on {U8(gm + GmComp + 0x78, 0xFF)} BFC {I32(gm + 0xBFC, -1)} gathers left {left} E14 {U32(gm + 0xE14):X} 92C {U32(gm + 0x92C):X}" +
                     ((U32(gm + 0x92C, 0) & 0x800) != 0 ? " (removed by the game: kill-on-pick)" : "") +
                     (countItem > 0 && PouchReady() ? $"; item {countItem} in the pouch {countBefore} -> {_fCount(countItem, 0)}" : "");
            if (taken > 0 && left == startLeft && U8(gm + GmComp + 0x78, 0) != 0) { _blocked.Add(p.Id); result += "; no progress: left alone for this stage"; }
            return taken > 0 ? Outcome.Picked : Outcome.Failed;
        }

        private Outcome PickInsect(long pl, Point p, out string result)
        {
            long gm = p.Owner;
            FillRequest(p.Filler, gm);
            int reqItem = *(int*)(_req + 0x1C), reqCount = *(int*)(_req + 0x20), reqCat = *(int*)(_req + 0x18), btn = *(int*)(_req + 0x10);
            byte cannot = *(byte*)(_req + 0x24);
            string req = $"request button {btn} category {reqCat} item {reqItem} count {reqCount}";
            if (*(long*)(_req + 0x08) != gm) { result = "request target changed by the filler"; return Outcome.Refused; }
            bool itemOk = p.Cls.Insect == 32 ? reqItem >= 49 && reqItem <= 53 : reqItem == 952 || reqItem == 953;
            if (btn != 7 || reqCat != 1 || !itemOk) { _blocked.Add(p.Id); result = $"unexpected request ({req}): left alone for this stage"; return Outcome.Refused; }
            if (_config.SkipItemIds.Contains(reqItem)) { result = $"item {reqItem} in SkipItemIds"; return Outcome.Refused; }
            var po = PouchCheck(reqItem, reqCount, out int kind, out string text);
            if (cannot != 0 || po != Outcome.Picked)
            {
                _lastItem = reqItem; _lastKind = kind; _lastCat = reqCat;
                result = cannot != 0 ? $"the game says it cannot be taken now ({req}){(text != null ? ": " + text : "")}" : text;
                return po == Outcome.PouchFull || po == Outcome.PouchNoSlot ? po : Outcome.Refused;
            }
            if (!PickupTimingOk(pl, reqCat, out var timing)) { result = timing; return Outcome.Refused; }
            string why = OneLot(pl, gm, false);
            if (why != null) { result = why; return Outcome.Failed; }
            // the spot hides itself; check it in the same frame, so a spot that did not hide is never picked again
            bool hidden = p.Cls.Insect == 32
                ? U8(gm + 0x11B6, 0) == 1 && I32(gm + 0x1B18, 0) == 4 && I32(gm + 0xBFC, 0) == 2
                : U8(gm + 0x263C, 1) == 0 && U8(gm + GmComp + 0x78, 1) == 0;
            result = $"{req}; spot now {(p.Cls.Insect == 32 ? $"11B6 {U8(gm + 0x11B6)} 1B18 {I32(gm + 0x1B18)} BFC {I32(gm + 0xBFC)}" : $"263C {U8(gm + 0x263C)} component {U8(gm + GmComp + 0x78)}")}";
            if (!hidden) { _blocked.Add(p.Id); result += "; it did not hide: left alone for this stage"; }
            return Outcome.Picked;
        }

        private Outcome PickTrack(long pl, Point p, out string result)
        {
            long pop = pl + 0x7940, tr = p.Owner;
            long info = Ptr(tr + TraceData);
            var key = (tr, info, (long)U64(info + 0x50, 0));
            _tracksTaken.Add(key);   // never again, whatever happens below
            if (I32(pl + 0x7B7C, 2) != 0) { result = "the track state is not 0"; return Outcome.Failed; }
            NativeMemory.Clear((void*)_req, 0x28);
            *(long*)(_req + 0x00) = _exe + RvaReq4Vtbl;
            *(long*)(_req + 0x08) = tr;
            _fSetTrace((nint)pop, _req);
            int st = I32(pl + 0x7B7C, -1);
            if (st != 1 || Ptr(pl + 0x7AE0) != tr) { result = $"the track target was not set (state {st})"; return Outcome.Failed; }
            _fBeginTrace((nint)pop);
            st = I32(pl + 0x7B7C, -1);
            if (st != 2) { result = $"the track pickup did not start (state {st})"; return Outcome.Failed; }
            _fTraceGetEnd((nint)pl);
            st = I32(pl + 0x7B7C, -1);
            if (st != 0)
            {
                _fCancelTrace((nint)pop);
                result = $"the track pickup did not finish (state {st}); cancelled, state now {I32(pl + 0x7B7C, -1)}";
                return Outcome.Failed;
            }
            long info2 = Ptr(tr + TraceData);
            uint a8 = info2 != 0 ? U32(info2 + 0xA8, 0) : 0;
            result = $"track data +0xA8 now {a8:X} ({((a8 & 2) == 0 ? "taken" : "STILL PICKABLE")}), +0x88 {(info2 != 0 ? I32(info2 + 0x88) : -1)} +0x8C {(info2 != 0 ? I32(info2 + 0x8C) : -1)}";
            return Outcome.Picked;
        }

        // ---------- automatic pouch reset through PouchResetKey (optional; nothing happens without it) ----------
        private double _lastResetAt = -1000;
        private int _resetsThisStage, _resetForItem = -1;
        private readonly HashSet<int> _resetUseless = new();   // items a reset did not make room for (this stage)
        private static object _pm;

        // The game's "replace an item" window. Its confirm removes whatever is in the chosen slot at that moment, so the
        // pouch is never put back while it is open or about to open. The window is found in the game's GUI list and its
        // open flags are tested as the game itself does it. null = closed (or not created); otherwise why not.
        private string ReplaceWindowState()
        {
            if (!_guiOk) return "the replace window check is off (code not as expected)";
            long sg = Ptr(_exe + RvaGui);
            if (sg == 0) return "no sGui";
            uint n = U32(sg + 0x268, 0xFFFFFFFF);
            long list = Ptr(sg + 0x278);
            if (n > 4096 || (n > 0 && list == 0)) return "the GUI list is not readable";
            for (uint i = 0; i < n; i++)
            {
                long g = Ptr(list + 8L * i);
                if (g == 0) continue;
                if (!TryRead(g, out long vt) || vt != _exe + RvaReplaceVtbl) continue;
                uint fl = U32(g + 0x2298, 0xFFFFFFFF);
                return (fl & 0x80000011) == 0 ? null : $"the replace-an-item window is open or pending (0x{fl:X})";
            }
            return null;
        }
        private static MethodInfo _getPlugins;

        private static MethodInfo PouchApi(string name, Type[] args)
        {
            if (_pm == null)
            {
                var t = typeof(IPlugin).Assembly.GetType("SharpPluginLoader.Core.PluginManager");
                if (t == null) return null;
                _pm = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
                _getPlugins = t.GetMethod("GetPlugins", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            }
            if (_pm == null || _getPlugins == null) return null;
            // looked up again on every call: a plugin that was reloaded has a new type
            foreach (var p in _getPlugins.Invoke(_pm, null) as IPlugin[] ?? Array.Empty<IPlugin>())
            {
                if (p?.Name != "PouchResetKey") continue;
                var ver = p.GetType().GetMethod("ApiVersion", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (ver == null || ver.ReturnType != typeof(int) || (int)ver.Invoke(null, null) != 1) return null;
                return p.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null);
            }
            return null;
        }

        // Called instead of a pickup in the frame where a pickup was refused for the pouch. true = a reset was made.
        // With RespectPickupTiming on, a reset is made only while the hunter's current action would let the game take a
        // pickup (the game's own test): as far as that test tells, not in the middle of an attack or a dodge. With it off
        // (the default) the action is not tested, as for the pickups themselves.
        private bool TryAutoReset(Outcome why, double now, long pl)
        {
            var c = _config;
            if (!c.AutoPouchReset) return false;
            if (now - _lastResetAt < c.AutoPouchResetSeconds || _resetsThisStage >= c.AutoPouchResetMaxPerStage) return false;
            if (now - _lastPickAt < c.AutoPouchResetAfterPickSeconds || now - _gameBusyAt < 2.0) return false;
            if (_lastKind != 0) return false;          // item pouch only (materials go to the box through TrySendMaterials; ammo may be off in PouchResetKey)
            if (_resetUseless.Contains(_lastItem)) return false;
            if (_lastItem == _resetForItem && now - _lastResetAt < 60.0) { _resetUseless.Add(_lastItem); Write($"auto pouch reset: did not help for item {_lastItem}; not tried again for it in this stage"); return false; }
            string gui = ReplaceWindowState();
            if (gui != null) { Count("auto reset: " + gui); return false; }
            // not now: nothing is counted, and a later refusal tries again
            if (c.RespectPickupTiming && !PickupTimingOk(pl, _lastCat, out var timing)) { Count("auto reset: " + timing); return false; }
            try
            {
                bool helps;
                if (why == Outcome.PouchFull)
                {
                    var start = PouchApi("ApiStartCount", new[] { typeof(int) });
                    if (start == null) return false;
                    int startCount = (int)start.Invoke(null, new object[] { _lastItem });
                    if (startCount < 0) return false;
                    helps = _fCount(_lastItem, 0) > startCount;              // the extras go to the box
                }
                else
                {
                    var frees = PouchApi("ApiFreesSlot", Type.EmptyTypes);
                    if (frees == null) return false;
                    helps = (bool)frees.Invoke(null, null);
                }
                if (!helps) return false;
                var reset = PouchApi("ApiResetNow", new[] { typeof(bool), typeof(string) });
                if (reset == null) return false;
                _lastResetAt = now;
                _resetForItem = _lastItem;
                _resetsThisStage++;
                var r = reset.Invoke(null, new object[] { !c.AutoPouchResetChat, "PickupAll" }) as string;
                Write($"AUTO POUCH RESET ({(why == Outcome.PouchFull ? $"item {_lastItem} at its limit or would not fit" : $"no free slot for item {_lastItem}")}): {r ?? "PouchResetKey did nothing"} ({_resetsThisStage} this stage)");
                return r != null;
            }
            catch (Exception e) { Write($"auto pouch reset error: {e.GetType().Name}: {e.Message}"); return false; }
        }

        // ---------- materials to the item box through PouchResetKey (optional; nothing happens without it) ----------
        // PouchResetKey.ApiSendMaterials(bool quiet, string by), game thread only. It returns null when it did nothing and
        // will not help now, "log only: ..." when it only wrote what it would send, and "sent ..." when it moved at least
        // one item to the box. What may go (appraisal items, its keep list...) is PouchResetKey's decision.
        private enum MatTry { Sent, NotNow, No }
        private const int MatNullsToStop = 3;                  // calls in a row that did nothing: not asked again in the stage
        private const double MatPendSeconds = 10.0;            // a request held only by a wait is kept this long
        private const double MatLogOnlyPause = 30.0;           // no call this long after a "log only:" answer
        private double _lastMatAt = -1000, _matPendAt, _matPendFirst, _matPendNext;
        private int _matCalls, _matNulls, _matPendItem, _matPendCat, _matPendHave = -1;
        private bool _matStopped, _matPendOn;
        private Outcome _matPendWhy;
        private readonly HashSet<uint> _matWaiting = new();   // entry ids refused for the material pouch since the last send
        private readonly HashSet<int> _matNoHelp = new();     // items a call made no room for (this stage)
        private double _matLogOnlyUntil = -1000;
        // a take-all stopped by the pouch after taking some (set by PickGm; kind -1 = none)
        private int _partialItem, _partialKind = -1, _partialCat;
        private Outcome _partialWhy;

        // Did a call to PouchResetKey make room for the refused item? At its limit (PouchFull): its pouch count fell below
        // haveBefore. No free slot (PouchNoSlot): the pouch check passes now.
        private bool RoomMade(Outcome why, int item, int haveBefore, out string detail)
        {
            if (!PouchReady()) { detail = "pouch functions not ready"; return false; }
            if (!ItemInList(item)) { detail = $"item {item} not in the game's item list"; return false; }
            if (why == Outcome.PouchFull)
            {
                int have = _fCount(item, 0);
                detail = $"have {haveBefore} -> {have}";
                return have < haveBefore;
            }
            var po = PouchCheck(item, 0, out _, out string text);
            detail = po == Outcome.Picked ? "a slot is free" : text;
            return po == Outcome.Picked;
        }

        // For a pickup refused for the material pouch (why, item and request category of that refusal). Sent = PouchResetKey
        // moved materials to the box and that made room for the item; NotNow = only a wait or the replace window holds it
        // (worth asking again soon); No = not allowed, or the call did not help (no retry).
        // PouchResetKey does not know which item was refused (it may keep it: appraisal items, its keep list, a full box
        // stack), so after every answer the item itself is checked again (RoomMade). An item the call made no room for is
        // not asked for again in this stage, whatever the answer was; a call made for another item still sends it along
        // when PouchResetKey lets it go. After "log only:" no call is made for MatLogOnlyPause seconds.
        private MatTry TrySendMaterials(Outcome why, int item, int cat, double now, long pl, string note = "")
        {
            var c = _config;
            if (!c.AutoSendMaterials || _matStopped || _matCalls >= c.AutoSendMaterialsMaxPerStage) return MatTry.No;
            if (_matNoHelp.Contains(item) || now < _matLogOnlyUntil) return MatTry.No;
            if (now - _lastMatAt < c.AutoSendMaterialsSeconds) return MatTry.NotNow;
            // the same waits as the automatic reset: PouchResetKey writes the pouch and the box
            if (now - _lastPickAt < c.AutoPouchResetAfterPickSeconds || now - _gameBusyAt < 2.0) return MatTry.NotNow;
            string gui = ReplaceWindowState();
            if (gui != null) { Count("auto send materials: " + gui); return MatTry.NotNow; }
            if (c.RespectPickupTiming && !PickupTimingOk(pl, cat, out var timing)) { Count("auto send materials: " + timing); return MatTry.NotNow; }
            _lastMatAt = now;
            _matCalls++;
            _matPendOn = false;                                // this call serves any request held before
            int haveBefore = why == Outcome.PouchFull && PouchReady() && ItemInList(item) ? _fCount(item, 0) : 0;
            string r = null, err = null;
            try
            {
                var send = PouchApi("ApiSendMaterials", new[] { typeof(bool), typeof(string) });
                if (send == null) err = "PouchResetKey (with ApiSendMaterials, API version 1) not found";
                else r = send.Invoke(null, new object[] { !c.AutoSendMaterialsChat, "PickupAll" }) as string;
            }
            catch (Exception e)
            {
                var x = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                err = $"error {x.GetType().Name}: {x.Message}";
            }
            Write($"AUTO SEND MATERIALS ({(why == Outcome.PouchFull ? $"item {item} at its limit or would not fit" : $"no free slot for item {item}")}, pouch kind 2{note}{(_others ? ", other hunters are there" : "")}): " +
                  $"{r ?? (err != null ? "null (" + err + ")" : "null (PouchResetKey did nothing)")} ({_matCalls} this stage)");
            bool sent = r != null && r.StartsWith("sent ", StringComparison.Ordinal);
            bool logOnly = r != null && r.StartsWith("log only:", StringComparison.Ordinal);
            bool room = RoomMade(why, item, haveBefore, out string roomText);
            if (sent)
            {
                _matNulls = 0;
                // the points refused for the material pouch are tried again soon (they waited 5 s otherwise)
                foreach (var id in _matWaiting)
                    if (_recent.TryGetValue(id, out var until) && until > now + 1.0) _recent[id] = now + 1.0;
                _matWaiting.Clear();
                if (room) return MatTry.Sent;
            }
            if (!room && err == null)
            {
                _matNoHelp.Add(item);
                Write($"auto send materials: no room made for item {item} ({roomText}); not asked again for it in this stage");
            }
            // "sent" without room for this item: PouchResetKey works, so not counted toward the stop
            if (sent) return MatTry.No;
            // "log only:" changed nothing (the point stays refused): not counted toward the stop; a pause before the next call
            if (logOnly) { _matLogOnlyUntil = now + MatLogOnlyPause; return MatTry.No; }
            // null, an error, PouchResetKey not found or an answer it does not give (counted as nothing done)
            if (++_matNulls >= MatNullsToStop && !_matStopped)
            {
                _matStopped = true;
                Write($"auto send materials: {_matNulls} calls in a row did nothing; not asked again in this stage");
            }
            return MatTry.No;
        }

        // A request held only by a wait (or the replace window), or a take-all stopped by the material pouch: kept for
        // MatPendSeconds after the last one and made by TryPendingMaterials when every wait allows it.
        private void HoldMaterials(Outcome why, int item, int cat, double now, uint id)
        {
            var c = _config;
            if (!c.AutoSendMaterials || _matStopped || _matCalls >= c.AutoSendMaterialsMaxPerStage || _matNoHelp.Contains(item)) return;
            if (_matWaiting.Count < 256) _matWaiting.Add(id);
            if (!_matPendOn) _matPendFirst = now;
            _matPendOn = true; _matPendWhy = why; _matPendItem = item; _matPendCat = cat; _matPendAt = now;
            // the count of a full stack when it was refused (PouchResetKey may send the materials on its own meanwhile)
            _matPendHave = why == Outcome.PouchFull && PouchReady() && ItemInList(item) ? _fCount(item, 0) : -1;
            _matPendNext = now + 0.1;   // the waits were just asked in this frame (or this frame picked something)
        }

        // Every frame in which every pickup gate is open (game thread, after the pickups of the frame), at most every 0.1 s.
        private void TryPendingMaterials(double now, long pl)
        {
            if (!_matPendOn) return;
            var c = _config;
            if (now - _matPendAt > MatPendSeconds || !c.AutoSendMaterials || _matStopped || _matCalls >= c.AutoSendMaterialsMaxPerStage) { _matPendOn = false; return; }
            if (now < _matPendNext) return;
            _matPendNext = now + 0.1;
            // a slot came free meanwhile (materials moved by hand at a box): nothing to do. A full stack is not checked
            // here (the room it needs is not kept); it is given up after MatPendSeconds.
            if (_matPendWhy == Outcome.PouchNoSlot && PouchCheck(_matPendItem, 0, out _, out _) == Outcome.Picked) { _matPendOn = false; return; }
            // a full stack that became smaller meanwhile (PouchResetKey sent the materials on its own when the material
            // pouch was nearly full): room was made, so no call (it would find nothing of that item and count as no
            // help); the refused points are tried again soon.
            if (_matPendWhy == Outcome.PouchFull && _matPendHave > 0 && PouchReady() && ItemInList(_matPendItem) && _fCount(_matPendItem, 0) < _matPendHave)
            {
                Write($"auto send materials: item {_matPendItem} went from {_matPendHave} to {_fCount(_matPendItem, 0)} meanwhile (sent by PouchResetKey on its own?); the held request is dropped");
                foreach (var id in _matWaiting)
                    if (_recent.TryGetValue(id, out var until) && until > now + 1.0) _recent[id] = now + 1.0;
                _matWaiting.Clear();
                _matPendOn = false;
                return;
            }
            var t = TrySendMaterials(_matPendWhy, _matPendItem, _matPendCat, now, pl, $", {now - _matPendFirst:0.0} s after the first refusal");
            if (t != MatTry.NotNow) _matPendOn = false;
        }

        // ---------- the near list (points within reach, judged every frame) ----------
        private sealed class NearRef
        {
            public int Index;            // table index where it was last seen (-1 = not known now)
            public uint Id;
            public long Owner;           // kept only to compare with the owner read from the table; never dereferenced
            public Cat Cat;
            public string Cls;
            public float LastDist, MinDist = 999f, MinDy;
            public double First, Last, InRangeSec;
            public bool InRange, WasInRange, Picked, Takeable;
            public bool HeldOnPurpose;   // in reach while a gate held everything on purpose (read only, quest ended)
            public int Judged, GatedFrames, SeenPass;
            public string LastWhy, LastGate, LastTry;   // last judgement in reach, last gate, last pickup try (pouch, "cannot", ...)
            public double RefusedAt = -100;   // last time Refusal gave a reason (then judged again after 0.5 s)
        }
        private readonly Dictionary<uint, NearRef> _near = new();   // entry id -> near reference
        private const float NearMargin = 2f;
        private const string NearTried = "tried in the near list";
        private const int NearPerFrame = 12, NearLookDown = 16;
        private readonly byte[] _one = new byte[EntrySize];
        private readonly byte[] _blk = new byte[(NearLookDown + 1) * EntrySize];
        private readonly HashSet<uint> _leftSeen = new();   // ids written as LEFT UNTOUCHED in this stage
        private readonly HashSet<uint> _pickedIds = new();  // ids picked in this stage (kept when a reference is made again)
        private int _leftLogged, _passNo;

        private NearRef NearOf(Point p) => _near.TryGetValue(p.Id, out var r) && r.Owner == p.Owner ? r : null;

        // what the point looks like now: still on, with something to take, and not refused for ever by its kind, its class
        // or the settings (these refusals are written once as "not picked" by the slice): only something temporary can
        // keep the plugin from taking it (pouch, "cannot be taken now", being picked, still flying, a gate)
        private bool LooksTakeable(Point p)
        {
            if (p.Cat == Cat.Gather || p.Cat == Cat.Drop)
            {
                if (!(p.GmRead && p.CompOk && p.Enabled != 0 && p.Bfc == 0 && p.D9C > 0 && (p.F92C & 0x800) == 0)) return false;
                if (p.Kind != 2 || !p.Cls.KnownCode || p.DA0 != 0 || (p.E14 & 0x2000) != 0) return false;
                if (ItemLess.Contains(p.Item) || p.F8D8 == 0x84) return false;
                if (p.Cat == Cat.Drop && p.DropType == 3) return false;                                   // slinger pile
                if (p.Cls.Shared && _others) return false;
                if (_config.SkipItemIds.Count > 0)
                {
                    int given = p.DA0 == 0 && p.D90 > 0 && p.D88 <= 15 && p.LotItem != 0 && p.LotCount > 0 ? p.LotItem : p.Item;
                    if (_config.SkipItemIds.Contains(given)) return false;
                }
                return FillerOk(p);
            }
            if (p.Cat == Cat.Insect)
            {
                if (!p.InsectRead || !p.CompOk || p.Enabled == 0 || p.Kind != 2 || p.Category != 7) return false;
                bool shown = p.Cls.Insect == 32
                    ? p.Ec == 32 && p.Var >= 1 && p.Var <= 5 && p.Bfc == 0 && p.B11B6 == 0 && p.I1B18 != 4 && p.I1B18 != 5
                    : p.B263C != 0;
                return shown && FillerOk(p);
            }
            return false;
        }

        // called for every point read (slice and near list): adds it when it is within its range + NearMargin, updates it,
        // and takes it off when it is farther (then "LEFT UNTOUCHED" when it was in reach, still takeable and never picked)
        private void NoteNear(Point p, double now)
        {
            if (p.Cat != Cat.Gather && p.Cat != Cat.Drop && p.Cat != Cat.Insect) return;   // tracks: the slice is enough
            float range = RangeOf(p.Cat);
            _near.TryGetValue(p.Id, out var r);
            if (r != null && r.Owner != p.Owner)
            {
                _near.Remove(p.Id);   // the id is used by another object now: the old one is gone
                r = null;
            }
            if (range < 0)
            {
                if (r != null) _near.Remove(p.Id);   // the kind was switched off: not "left behind"
                return;
            }
            if (p.Dist > range + NearMargin)
            {
                if (r != null)
                {
                    if (p.GmRead || p.InsectRead) r.Takeable = LooksTakeable(p);
                    LeaveNear(r, now, $"now {p.Dist:0.0} m away");
                }
                return;
            }
            if (r == null)
            {
                if (_near.Count >= 64) return;
                r = new NearRef { Id = p.Id, Owner = p.Owner, Cat = p.Cat, Cls = p.Cls.Name, First = now, Last = now };
                _near[p.Id] = r;
            }
            bool inRange = p.Dist <= range && Math.Abs(p.Dy) <= Math.Clamp(_config.MaxHeightMeters, 0.5f, 50f);
            if (inRange && r.InRange) r.InRangeSec += now - r.Last;
            r.InRange = inRange;
            if (inRange) r.WasInRange = true;
            r.Index = p.Index;
            r.Cat = p.Cat;
            r.LastDist = p.Dist;
            if (p.Dist < r.MinDist) { r.MinDist = p.Dist; r.MinDy = p.Dy; }
            if (p.GmRead || p.InsectRead) r.Takeable = LooksTakeable(p);   // only from a read with the class values
            else if (p.Enabled == 0) r.Takeable = false;
            // off or empty now (taken, or not grown back yet): a regrowth later is a new chance, so "picked" is cleared
            if (p.Enabled == 0 || (p.GmRead && (p.Bfc != 0 || p.D9C == 0)) || (p.InsectRead && !r.Takeable))
            {
                r.Picked = false;
                _pickedIds.Remove(p.Id);
            }
            r.SeenPass = _passNo;
            r.Last = now;
        }

        private void LeaveNear(NearRef r, double now, string how)
        {
            _near.Remove(r.Id);
            if (r.Picked || _pickedIds.Contains(r.Id) || !r.WasInRange || !r.Takeable) return;
            if (r.HeldOnPurpose) return;   // read only, quest ended: left on purpose
            if (_leftLogged >= 200 || !_leftSeen.Add(r.Id)) return;    // once per point and stage
            _leftLogged++;
            Write($"LEFT UNTOUCHED: {CatName[(int)r.Cat]} {r.Cls} id {r.Id}: closest {r.MinDist:0.0} m (dy {r.MinDy:0.0}), in reach {r.InRangeSec:0.0} s, " +
                  $"judged {r.Judged} time(s), gated {r.GatedFrames} frame(s) in reach{(r.LastGate != null ? $" (last gate: {r.LastGate})" : "")}, " +
                  $"last reason: {r.LastWhy ?? "never judged"}{(r.LastTry != null ? $", last try: {r.LastTry}" : "")}; {how} (stage {_stage})");
        }

        // the filler of the entry is the expected one (the same test as Refusal; the answer is kept per filler vtable)
        private readonly Dictionary<long, bool> _fillerOk = new();
        private bool FillerOk(Point p)
        {
            long fv = Plausible(p.Filler) ? Ptr(p.Filler) : 0;
            if (fv == 0 || !InExe(fv)) return false;
            if (!_fillerOk.TryGetValue(fv, out bool ok))
            {
                ok = TryRead(fv + 0x10, out long fill) && fill == _exe + RvaGmFiller;
                if (_fillerOk.Count < 256) _fillerOk[fv] = ok;
            }
            return ok;
        }

        // at the end of each pass: references not seen during the whole pass and not found for 0.5 s are gone from the table
        // (a reference followed every 0.25 s can be passed over by a short pass when an erase moves it below the cursor)
        private void NearPassEnd()
        {
            double now = Now;
            foreach (var r in _near.Values.Where(r => r.SeenPass != _passNo && (r.Index < 0 || now - r.Last > 0.5)).ToList()) _near.Remove(r.Id);
            _passNo++;
        }

        // a gate that keeps everything on purpose: nothing left behind under it is a miss
        private bool OnPurpose(string gate) =>
            gate == "read only" || gate == "quest ended" || gate == "every kind off" || gate == "functions not as expected";

        // why Refusal said "" (not picked, nothing to report) for a point
        private string SilentWhy(Point p)
        {
            float range = RangeOf(p.Cat);
            if (range < 0) return "kind switched off";
            if (p.Dist > range) return $"beyond {range:0.#} m";
            if (Math.Abs(p.Dy) > Math.Clamp(_config.MaxHeightMeters, 0.5f, 50f)) return $"height {p.Dy:0.0} m";
            if (_blocked.Contains(p.Id)) return "left alone for this stage";
            if (_recent.TryGetValue(p.Id, out var until) && Now < until) return "waiting after the last try";
            if (p.Cat == Cat.Track) return "track taken or not active";
            if (p.Cat == Cat.Insect) return "insect spot hidden or not active";
            if (p.CompOk && p.Comp.Enabled == 0) return "switched off by the game";
            return "not picked";
        }

        // a reference worth a pickup try now: it looked takeable when last read, and no wait or block holds it
        private bool Judgeable(NearRef r, double now) =>
            r.Takeable && !_blocked.Contains(r.Id) && !(_recent.TryGetValue(r.Id, out var until) && now < until) && now - r.RefusedAt >= 0.5;

        private static Point Lost(NearRef r) { r.Index = -1; return null; }   // moved far or gone: the slice finds it again

        // The entry of a reference, read again from the table in this frame (null when it is not found). The game erases an
        // entry by moving the later ones down and adds new ones at the end with a rising id, so when the stored index holds
        // another entry, the entry is looked for up to NearLookDown entries lower.
        private Point ReRead(NearRef r, long mgr, ulong count, V3 pp)
        {
            if (r.Index < 0 || count == 0) return Lost(r);
            long i0 = Math.Min(r.Index, (long)count - 1);
            if (!TryReadBytes(mgr + EntryBase + i0 * EntrySize, _one, EntrySize)) return Lost(r);
            if (BU(_one, EId) == r.Id && BL(_one, EOwner) == r.Owner)
                return ReadPoint(_one, 0, (int)i0, pp, false, out var p0) ? p0 : Lost(r);
            long lo = Math.Max(0, i0 - NearLookDown);
            int n = (int)(i0 - lo);
            if (n <= 0 || !TryReadBytes(mgr + EntryBase + lo * EntrySize, _blk, n * EntrySize)) return Lost(r);
            for (int k = n - 1; k >= 0; k--)
            {
                uint id = BU(_blk, k * EntrySize + EId);
                if (id < r.Id) break;   // only lower ids below: it is gone
                if (id == r.Id && BL(_blk, k * EntrySize + EOwner) == r.Owner)
                    return ReadPoint(_blk, k * EntrySize, (int)(lo + k), pp, false, out var p1) ? p1 : Lost(r);
            }
            return Lost(r);
        }

        // Every frame: the near points worth a try, closest to their range first (at most NearPerFrame), read again from the
        // table in this frame; a point just outside reach is read every frame and judged as soon as it is in reach. The other
        // near points are read again every 0.25 s (also while the pickup gate is closed) only to follow them.
        // true = a pickup was tried.
        private bool JudgeNear(long pl, V3 pp, string pickGate, bool trackOk, double now)
        {
            if (_near.Count == 0) return false;
            long mgr = Ptr(_exe + RvaPopMgr);
            if (mgr == 0 || !TryRead(mgr + CountOff, out ulong count) || count > MaxEntries) return false;
            bool gated = pickGate != null;
            if (gated && pickGate != "too soon")
            {
                bool onPurpose = OnPurpose(pickGate);
                foreach (var r in _near.Values)
                    if (r.InRange) { if (onPurpose) r.HeldOnPurpose = true; else { r.HeldOnPurpose = false; r.GatedFrames++; r.LastGate = pickGate; } }
            }
            var known = _near.Values.Where(r => r.Index >= 0).ToList();
            var judge = gated ? new List<NearRef>()
                              : known.Where(r => Judgeable(r, now)).OrderBy(r => r.LastDist - Math.Max(0f, RangeOf(r.Cat))).Take(NearPerFrame).ToList();
            foreach (var r in known.Where(r => !judge.Contains(r) && now - r.Last >= 0.25).OrderBy(r => r.Last).Take(8).ToList())
            {
                var q = ReRead(r, mgr, count, pp);
                if (q != null) NoteNear(q, now);
            }
            foreach (var r in judge)
            {
                var p = ReRead(r, mgr, count, pp);
                if (p == null) continue;
                NoteNear(p, now);
                var nr = NearOf(p);
                if (nr == null || !nr.InRange || !Judgeable(nr, now)) continue;
                if (JudgeAndPick(pl, p, null, trackOk, now, false)) return true;
            }
            return false;
        }

        // ---------- track watch (log only) ----------
        private sealed class Watch { public string How; public double At; public int Step; public bool SeenThisPass; public string Last; }
        private readonly Dictionary<uint, Watch> _watch = new();
        private static readonly double[] WatchSteps = { 0.5, 2.0, 10.0, 30.0 };

        // the values of a track that show whether it is still there (read in this frame)
        private string TraceState(long unit)
        {
            long d = Ptr(unit + TraceData);
            string data = d == 0 ? "data none" : $"data +0xA4 {U32(d + 0xA4):X} +0xA8 {U32(d + 0xA8):X} +0x88 {I32(d + 0x88)} +0x8C {I32(d + 0x8C)} +0x38 {U8(d + 0x38)} +0x34 {I32(d + 0x34)}";
            return $"unit state 0x{U32(unit + 0xC):X} component on {U8(unit + TraceComp + 0x78)} near {U8(unit + TraceComp + 0x79)}, {data}";
        }

        private void StartWatch(uint id, string how, double now, string state)
        {
            if (_watch.Count >= 64) return;
            _watch[id] = new Watch { How = how, At = now, Last = state };
            Write($"TRACK WATCH id {id} ({how} pickup): {state}");
        }

        private void WatchSeen(Point p, double now)
        {
            var w = _watch[p.Id];
            w.SeenThisPass = true;
            if (w.Step >= WatchSteps.Length || now - w.At < WatchSteps[w.Step]) return;
            while (w.Step < WatchSteps.Length && now - w.At >= WatchSteps[w.Step]) w.Step++;
            string st = TraceState(p.Owner);
            Write($"TRACK WATCH id {p.Id} ({w.How}) +{now - w.At:0.0} s at {p.Dist:0.0} m: {st}{(st == w.Last ? " (unchanged)" : "")}");
            w.Last = st;
            if (w.Step >= WatchSteps.Length) { _watch.Remove(p.Id); Write($"TRACK WATCH id {p.Id} ({w.How}): still in the table after {WatchSteps[^1]:0} s; watch ended"); }
        }

        private void WatchPassEnd()
        {
            if (_watch.Count == 0) return;
            foreach (var (id, w) in _watch.ToList())
            {
                // started during this pass: not judged yet
                if (!w.SeenThisPass && Now - w.At > 2.0) { Write($"TRACK WATCH id {id} ({w.How}): left the table after {Now - w.At:0.0} s"); _watch.Remove(id); }
                else w.SeenThisPass = false;
            }
        }

        // ---------- the scan, a slice per frame ----------
        private sealed class PassStats
        {
            public readonly int[] KindAll = new int[7];                 // kind 0..5, 6 = other
            public readonly int[] CatNear = new int[NCat], CatNearOn = new int[NCat], CatNearUnknown = new int[NCat];
            public readonly Dictionary<string, int>[] ClassNear = Enumerable.Range(0, NCat).Select(_ => new Dictionary<string, int>()).ToArray();
            public int Entries, Unreadable, Frames;
        }

        private static readonly string[] CatName = { "drop", "slinger ammo", "gather", "track", "monster", "other", "insect" };
        private int _cursor;
        private PassStats _pass = new();
        private readonly HashSet<long> _classSeen = new();   // vtables written as "class" in this stage
        private byte[] _tbl = new byte[EntrySize * 512];
        private string _lastSummaryText;
        private double _lastSummaryAt = -1000;
        private double _frameMsSum, _frameMsMax;
        private int _frames;
        private readonly Dictionary<string, int> _reasons = new();   // why points were not picked / gates (30 s)
        private double _nextReasons;

        private void Count(string reason)
        {
            if (reason.Length > 70) reason = reason.Substring(0, 70);
            _reasons[reason] = (_reasons.TryGetValue(reason, out var n) ? n : 0) + 1;
        }

        private void ScanSlice(long pl, V3 pp, string pickGate, bool trackOk)
        {
            var c = _config;
            long mgr = Ptr(_exe + RvaPopMgr);
            if (mgr == 0) return;
            if (!TryRead(mgr + CountOff, out ulong count) || count > MaxEntries) { _pass.Unreadable++; return; }
            if ((ulong)_cursor >= count)
            {
                FinishPass(count);
                _cursor = 0;
                if (count == 0) return;
            }
            int n = (int)Math.Min((ulong)c.EntriesPerFrame, count - (ulong)_cursor);
            if (_tbl.Length < n * EntrySize) _tbl = new byte[n * EntrySize];
            if (!TryReadBytes(mgr + EntryBase + (long)_cursor * EntrySize, _tbl, n * EntrySize)) { _pass.Unreadable++; _cursor = 0; return; }
            _pass.Frames++;
            double now = Now;
            int advance = n;
            for (int i = 0; i < n; i++)
            {
                _pass.Entries++;
                if (!ReadPoint(_tbl, i * EntrySize, _cursor + i, pp, false, out var p)) { _pass.Unreadable++; continue; }
                _pass.KindAll[p.Kind >= 0 && p.Kind <= 5 ? p.Kind : 6]++;
                if (_classSeen.Add(p.Cls.Vtable)) WriteClass(p);
                if (_flagCount != null && p.Cls.Gm) CountFlag(p);
                if (_watch.Count > 0 && p.Cls.Trace && _watch.ContainsKey(p.Id)) WatchSeen(p, now);
                if (p.Dist <= c.RangeMeters)
                {
                    int k = (int)p.Cat;
                    _pass.CatNear[k]++;
                    if (p.Enabled > 0) _pass.CatNearOn[k]++;
                    else if (p.Enabled < 0) _pass.CatNearUnknown[k]++;
                    var key = $"{p.Cls.Name} k{p.Kind}";
                    _pass.ClassNear[k][key] = (_pass.ClassNear[k].TryGetValue(key, out var m) ? m : 0) + 1;
                }
                NoteNear(p, now);
                if (!JudgeAndPick(pl, p, pickGate, trackOk, now)) continue;
                // one attempt per frame: the rest of the slice is read next frame (points within reach are judged
                // every frame through the near list, so nothing is passed over unjudged)
                advance = i + 1;
                break;
            }
            _cursor += advance;
            if (now >= _nextReasons)
            {
                _nextReasons = now + 30.0;
                if (_reasons.Count > 0)
                    Write($"not picked in the last 30 s: {string.Join(", ", _reasons.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} x{kv.Value}"))}; " +
                          $"picked so far: drops {_picked[(int)Cat.Drop]}, gathering {_picked[(int)Cat.Gather]} ({_lotsTaken} gathers), tracks {_picked[(int)Cat.Track]}, insects {_picked[(int)Cat.Insect]}" +
                          $"{(_flagPicked.Count > 0 ? "; from points with 92C 0x2000: " + string.Join(", ", _flagPicked.Select(kv => $"item {kv.Key} x{kv.Value}")) : "")}");
                _reasons.Clear();
                foreach (var key in _recent.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList()) _recent.Remove(key);
                if (_tracksTaken.Count > 4096) _tracksTaken.Clear();
            }
        }

        // Judge one point read in this frame and, when nothing stops it, pick it up. true = a pickup was tried (at most one
        // attempt per frame, picked or not).
        private bool JudgeAndPick(long pl, Point p, string pickGate, bool trackOk, double now, bool countRefusal = true)
        {
            var nr = NearOf(p);
            if (pickGate != null)
            {
                if (nr != null && nr.InRange && pickGate != "too soon" && pickGate != NearTried)
                {
                    if (OnPurpose(pickGate)) nr.HeldOnPurpose = true; else { nr.HeldOnPurpose = false; nr.LastGate = pickGate; }
                }
                return false;
            }
            string why = Refusal(p, pl, trackOk);
            if (nr != null && nr.InRange)
            {
                nr.Judged++;
                nr.HeldOnPurpose = false;
                nr.LastGate = null;
                if (why != null) nr.LastWhy = why == "" ? SilentWhy(p) : why;
            }
            if (why == "") return false;
            if (why != null)
            {
                if (nr != null) nr.RefusedAt = now;   // the near list judges it again after 0.5 s, not every frame
                if (countRefusal) Count(why);         // counted by the slice only, once per pass
                if (_refusedSeen.Count < 80 && _refusedSeen.Add(p.Id))
                    Write($"not picked: {CatName[(int)p.Cat]} {p.Cls.Name} id {p.Id} at {p.Dist:0.0} m (dy {p.Dy:0.0}): {why}{GmText(p, "values")}");
                return false;
            }
            // pick it up now (at most one per frame), with what was read in this frame
            Outcome res;
            string result;
            _partialKind = -1;
            try
            {
                res = p.Cat == Cat.Track ? PickTrack(pl, p, out result)
                    : p.Cat == Cat.Insect ? PickInsect(pl, p, out result)
                    : PickGm(pl, p, out result);
            }
            catch (Exception e) { res = Outcome.Failed; result = $"error {e.GetType().Name}: {e.Message}"; _blocked.Add(p.Id); }
            if (res == Outcome.Picked)
            {
                _picked[(int)p.Cat]++;
                _lastPickAt = now;
                // a take-all that stopped at the material pouch after taking some: the materials are sent to the box when
                // the waits allow (not in this frame: this pickup has just run)
                if (_partialKind == 2 && p.Cat != Cat.Track && p.Cat != Cat.Insect) HoldMaterials(_partialWhy, _partialItem, _partialCat, now, p.Id);
                _partialKind = -1;
                _pickedIds.Add(p.Id);
                if (nr != null) { nr.Picked = true; nr.LastTry = "picked"; }
                // a kill-on-pick point (drops, E14 0x2) has 92C 0x800 now: the game removes it in its own update later in
                // this frame (component off, 0.33 s fade, unit kill), so it is not "still on"
                bool removed = p.Cls.Gm && (U32(p.Owner + 0x92C, 0) & 0x800) != 0;
                bool stillOn = p.Cat != Cat.Track && p.Cat != Cat.Insect && !removed && U8(p.Owner + p.Cls.CompOff + 0x78, 0) != 0;
                // a run of pickups ends when the point switches off (the count is not carried over to the point's next
                // regrowth). A run may be as long as the gathers the point had at its start.
                int times = 0;
                if (stillOn)
                {
                    times = (_pickCount.TryGetValue(p.Id, out var pc) ? pc : 0) + 1;
                    _pickCount[p.Id] = times;
                    if (times == 1) _runStart[p.Id] = _lastStartLeft;
                }
                else { _pickCount.Remove(p.Id); _runStart.Remove(p.Id); }
                _recent[p.Id] = now + (stillOn ? 1.0 : 3.0);
                Write($"PICK {CatName[(int)p.Cat]} {p.Cls.Name} id {p.Id} at {p.Dist:0.0} m (dy {p.Dy:0.0}): {result}{(stillOn ? $"; still on after {times} pickup(s)" : "")} (stage {_stage}){GmText(p, "before")}");
                if (_w != null && p.GmRead && (p.F92C & DrawFlag) != 0)
                {
                    int given = p.DA0 == 0 && p.D90 > 0 && p.D88 <= 15 && p.LotItem != 0 && p.LotCount > 0 ? p.LotItem : p.Item;
                    _flagPicked[given] = (_flagPicked.TryGetValue(given, out var fp) ? fp : 0) + 1;
                }
                if (p.Cat == Cat.Track) StartWatch(p.Id, "plugin", now, TraceState(p.Owner));
                if (stillOn && times >= Math.Max(_config.MaxPicksPerPoint, (_runStart.TryGetValue(p.Id, out var rs) ? rs : 0) + 1))
                {
                    _blocked.Add(p.Id);
                    Write($"left alone for this stage: {p.Cls.Name} id {p.Id} is still on after {times} pickups in a row");
                }
            }
            else
            {
                if (nr != null) nr.LastTry = result;
                Count(result);
                bool pouch = res == Outcome.PouchFull || res == Outcome.PouchNoSlot;
                _recent[p.Id] = now + (pouch ? 5.0 : res == Outcome.Refused ? 30.0 : 10.0);   // not again for a while
                if (pouch)
                {
                    if (_refusedSeen.Count < 80 && _refusedSeen.Add(p.Id))
                        Write($"not picked (pouch): {CatName[(int)p.Cat]} {p.Cls.Name} id {p.Id} at {p.Dist:0.0} m: {result}{GmText(p, "values")}");
                    if (_lastKind == 2)
                    {
                        // the material pouch: PouchResetKey sends the materials to the item box
                        var m = TrySendMaterials(res, _lastItem, _lastCat, now, pl);
                        if (m == MatTry.Sent) _recent[p.Id] = now + 1.0;                    // try it again soon
                        else if (m == MatTry.NotNow) HoldMaterials(res, _lastItem, _lastCat, now, p.Id);
                    }
                    else if (TryAutoReset(res, now, pl)) _recent[p.Id] = now + 1.0;   // try it again soon
                }
                else if (res == Outcome.Refused)
                {
                    if (_refusedSeen.Count < 80 && _refusedSeen.Add(p.Id))
                        Write($"not picked: {CatName[(int)p.Cat]} {p.Cls.Name} id {p.Id} at {p.Dist:0.0} m: {result}{GmText(p, "values")}");
                }
                else Write($"pick failed: {CatName[(int)p.Cat]} {p.Cls.Name} id {p.Id} at {p.Dist:0.0} m: {result}{GmText(p, "values")}");
            }
            return true;
        }

        private void WriteClass(Point p)
        {
            long fv = Plausible(p.Filler) ? Ptr(p.Filler) : 0;
            long fill = fv != 0 && InExe(fv) && TryRead(fv + 0x10, out long f) ? f : 0;
            string Rva(long a) => a != 0 && InExe(a) ? $"exe+0x{a - _exe:X}" : (a == 0 ? "-" : $"0x{a:X}");
            string extra = p.Cls.GatherAll ? ", takes all gathers" : p.Cls.Insect != 0 ? ", insect" : p.Cls.Trace ? (p.Cls.TraceExact ? ", track" : ", track of an unknown vtable") : "";
            Write($"class seen: {p.Cls.Chain} (size 0x{p.Cls.Size:X}, vtable {Rva(p.Cls.Vtable)}{extra}) kind {p.Kind} category {p.Category} " +
                  $"component {(p.Cls.CompOff >= 0 ? $"+0x{p.Cls.CompOff:X} {(p.CompOk ? "ok" : "NOT matched")}" : "not known")}, " +
                  $"filler {(p.Filler == 0 ? "none" : $"vtable {Rva(fv)} fill {Rva(fill)}")}, first at {p.Dist:0.0} m");
        }

        private void FinishPass(ulong count)
        {
            WatchPassEnd();
            NearPassEnd();
            var s = _pass;
            _pass = new PassStats();
            if (s.Frames == 0) return;
            if (_flagCount != null) WriteFlagCount();
            double now = Now;
            var near = new List<string>();
            for (int k = 0; k < NCat; k++)
            {
                if (s.CatNear[k] == 0) continue;
                string on = s.CatNearUnknown[k] == s.CatNear[k] ? "" : $" (on {s.CatNearOn[k]}{(s.CatNearUnknown[k] > 0 ? $", ? {s.CatNearUnknown[k]}" : "")})";
                var classes = string.Join(", ", s.ClassNear[k].OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} x{kv.Value}"));
                near.Add($"{CatName[k]} {s.CatNear[k]}{on} [{classes}]");
            }
            string text = $"within {_config.RangeMeters:0.#} m: {(near.Count == 0 ? "nothing" : string.Join("; ", near))}";
            bool changed = text != _lastSummaryText;
            if ((changed && now - _lastSummaryAt >= _config.SummarySeconds) || now - _lastSummaryAt >= _config.HeartbeatSeconds)
            {
                string kinds = string.Join(" ", Enumerable.Range(1, 6).Where(i => s.KindAll[i] > 0).Select(i => i == 6 ? $"k?{s.KindAll[i]}" : $"k{i} {s.KindAll[i]}"));
                double avg = _frames > 0 ? _frameMsSum / _frames : 0;
                Write($"summary stage {_stage}: {text} | table {count} entries ({kinds}{(s.Unreadable > 0 ? $", unreadable {s.Unreadable}" : "")}), pass {s.Frames} frames | cost per frame avg {avg:0.000} ms, max {_frameMsMax:0.000} ms ({_frames} frames)");
                _lastSummaryText = text;
                _lastSummaryAt = now;
                _frameMsSum = 0; _frameMsMax = 0; _frames = 0;
            }
        }

        // ---------- the dump (key) ----------
        private void Dump(long pl, V3 pp, string gate)
        {
            var sw = Stopwatch.StartNew();
            long mgr = Ptr(_exe + RvaPopMgr);
            if (mgr == 0) { Write("DUMP: no pop manager"); return; }
            if (!TryRead(mgr + CountOff, out ulong count) || count > MaxEntries) { Write($"DUMP: entry count unreadable or too large ({count})"); return; }
            var tbl = new byte[(int)count * EntrySize];
            if (count > 0 && !TryReadBytes(mgr + EntryBase, tbl, tbl.Length)) { Write("DUMP: table unreadable"); return; }
            var pts = new List<Point>();
            var byClass = new Dictionary<string, int>();
            int bad = 0;
            for (int i = 0; i < (int)count; i++)
            {
                if (!ReadPoint(tbl, i * EntrySize, i, pp, false, out var p)) { bad++; continue; }
                var key = $"{p.Cls.Name} k{p.Kind} c{p.Category}";
                byClass[key] = (byClass.TryGetValue(key, out var m) ? m : 0) + 1;
                if (p.Dist <= _config.DumpRangeMeters) pts.Add(p);
            }
            // read the near ones again with their class values (same frame)
            var near = new List<Point>();
            foreach (var q in pts.OrderBy(x => x.Dist).Take(150))
                if (ReadPoint(tbl, q.Index * EntrySize, q.Index, pp, true, out var p2)) near.Add(p2);
            double ms = sw.Elapsed.TotalMilliseconds;
            string pg = pl != 0 ? (PickGate(pl, Now, out bool tOk) ?? $"ok (tracks {(tOk ? "ok" : "no")})") : "-";
            Write($"DUMP stage {_stage}, gate: {gate ?? "ok"}, pickup gate: {pg}; hunter at {pp}; table {count} entries ({bad} without a live owner), {pts.Count} within {_config.DumpRangeMeters:0.#} m; read in {ms:0.00} ms");
            Write("  " + HunterText(pl));
            foreach (var p in near)
            {
                string comp = p.CompOk ? $"comp +0x{p.Cls.CompOff:X} on {p.Comp.Enabled} near {p.Comp.Near} facing {p.Comp.Facing}"
                            : p.Cls.CompOff >= 0 ? $"comp +0x{p.Cls.CompOff:X} NOT matched" : "comp ?";
                string why = pl != 0 ? Refusal(p, pl, true) : "";
                string pick = why == null ? "would pick" : why == "" ? "-" : "no: " + why;
                Write($"  {p.Dist,5:0.0} m dy {p.Dy,5:0.0} | {CatName[(int)p.Cat]} | k{p.Kind} c{p.Category} id {p.Id} | {p.Cls.Name} 0x{p.Owner:X} state {p.Head.State} line {p.Head.LineNo & 0xFF} " +
                      $"pos {p.Head.Pos}{(p.CompOk ? $" comp pos {p.Comp.Pos}" : "")} | {comp}{(p.Extra != null ? " | " + p.Extra : "")} | {pick}");
            }
            // components of classes whose component offset is not known: search the owner (key press only)
            foreach (var p in near.Where(x => x.Cls.CompOff < 0 && !x.Cls.CompSearched).GroupBy(x => x.Cls).Select(g => g.First()))
            {
                p.Cls.CompSearched = true;
                int off = FindComp(p.Owner, p.Id, (int)Math.Min(Math.Max(p.Cls.Size, 0x800u), 0x30000u));
                if (off >= 0) { p.Cls.CompOff = off; Write($"  component of {p.Cls.Name} found at +0x{off:X} (owner size 0x{p.Cls.Size:X}); used from now on (checked by id each time)"); }
                else Write($"  component of {p.Cls.Name} not found inside the owner (size 0x{p.Cls.Size:X}); it is kept elsewhere");
            }
            foreach (var r in _near.Values.OrderBy(x => x.LastDist))
                Write($"  near list: {CatName[(int)r.Cat]} {r.Cls} id {r.Id} index {r.Index} at {r.LastDist:0.0} m (closest {r.MinDist:0.0}), in reach {(r.InRange ? "yes" : "no")} " +
                      $"({r.InRangeSec:0.0} s), takeable {(r.Takeable ? "yes" : "no")}, picked {(r.Picked ? "yes" : "no")}, judged {r.Judged}, gated {r.GatedFrames}, last reason: {r.LastWhy ?? "-"}, last try: {r.LastTry ?? "-"}");
            Write("  whole stage by class: " + string.Join(", ", byClass.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}")));
        }

        // the component of one point: +0x08 = owner and +0x70 = the entry id, 8-byte aligned, searched in the owner's memory
        private static int FindComp(long owner, uint id, int size)
        {
            var b = new byte[size];
            int got = 0;
            for (; got < size; got += 0x1000)
            {
                int n = Math.Min(0x1000, size - got);
                var part = new byte[n];
                if (!TryReadBytes(owner + got, part, n)) break;
                Array.Copy(part, 0, b, got, n);
            }
            for (int o = 0x10; o + 0x80 <= got; o += 8)
                if (BL(b, o + 8) == owner && BU(b, o + 0x70) == id) return o;
            return -1;
        }

        // the hunter's own pickup state
        private string HunterText(long pl)
        {
            var st = new int[5];
            for (int k = 0; k < 5; k++) st[k] = I32(pl + 0x7B70 + k * 4, -1);
            long ctl = Ptr(pl + 0x14F8);
            string trans = ctl == 0 ? "no action controller" :
                $"pickup transitions k1 {Cnt(ctl + 0x4C98)} k2 {Cnt(ctl + 0x4E60)} k3 {Cnt(ctl + 0x4DE0)} k4 {Cnt(ctl + 0x4E08)} k5 {Cnt(ctl + 0x4EA8)}";
            long sp = Ptr(_exe + RvaPlayerMgr);
            long pad = Ptr(_exe + RvaPad);
            long hp = Ptr(pl + 0x7630);
            return $"hunter: pop states {string.Join("/", st)}, targets k2 0x{Ptr(pl + 0x7AB0):X} k4 0x{Ptr(pl + 0x7AE0):X}; {trans}; " +
                   $"8954&7000 {(U32(pl + 0x8954, 0) & 0x7000):X}, 8948 bit5 {(U32(pl + 0x8948, 0) >> 5) & 1}, sPlayer+B008 {(sp != 0 ? F32(sp + 0xB008) : float.NaN):0.##} B00C {(sp != 0 ? F32(sp + 0xB00C) : float.NaN):0.##}, " +
                   $"pad lock {(pad != 0 ? ((U32(pad + 0xE68, 0) | U32(pad + 0xE88, 0)) & 3) : 99)}, health {(hp != 0 ? F32(hp + 0x64) : float.NaN):0}";
        }

        private static string Cnt(long a) => TryRead(a, out ulong v) ? v.ToString() : "?";

        // ---------- main loop ----------
        private int _updateErrors;

        public void OnUpdate(float deltaTime)
        {
            EmbeddedModMenu.EmbeddedMenu.Update();
            try
            {
                var c = _config;
                if (c == null || !_ok) return;
                double now = Now;
                FollowQuest(now);   // also while the mod is switched off
                bool front = GameInFront();
                bool dump = Edge(_vkDump, front, ref _dumpWas);
                if (!c.Enabled && !dump) return;
                long t0 = Stopwatch.GetTimestamp();

                long pl = 0;
                try { pl = Player.MainPlayer?.Instance ?? 0; } catch { pl = 0; }
                TrackStage(now, pl);
                // the game's own pickup action: nothing is done while any pop state is 2 and shortly after
                if (pl != 0)
                    for (int k = 0; k < 5; k++)
                        if (I32(pl + 0x7B70 + k * 4, 0) == 2) { _gameBusyAt = now; break; }
                // a track the hunter is picking by hand is watched too (read in this frame; kept by entry id only)
                if (pl != 0 && I32(pl + 0x7B7C, 0) == 2)
                {
                    long t = Ptr(pl + 0x7AE0);
                    if (t != 0 && TryRead(t, out long tvt) && tvt == _exe + RvaTraceVtbl && Ptr(t + TraceComp + 0x08) == t)
                    {
                        uint tid = U32(t + TraceComp + 0x70, 0);
                        if (tid != 0 && !_watch.ContainsKey(tid)) StartWatch(tid, "hand", now, TraceState(t));
                    }
                }
                string gate = Gate(pl, now);
                V3 pp = default;
                bool havePos = pl != 0 && TryRead(pl + 0x160, out pp);
                if (dump)
                {
                    if (havePos) Dump(pl, pp, gate);
                    else Write($"DUMP: no player position (gate: {gate ?? "ok"})");
                }
                if (!c.Enabled || gate != null || !havePos) return;
                _nearMeters = Math.Min(50f, Math.Max(c.RangeMeters, Math.Max(Math.Max(c.DropRangeMeters, c.TrackRangeMeters), Math.Max(c.GatherRangeMeters, c.InsectRangeMeters))));
                string pickGate = PickGate(pl, now, out bool trackOk);
                if (pickGate != null && pickGate != "too soon" && pickGate != "read only" && pickGate != "every kind off") Count("gate: " + pickGate);
                // the points within reach first (every frame), then the slice (which only counts when one was tried)
                bool tried = JudgeNear(pl, pp, pickGate, trackOk, now);
                ScanSlice(pl, pp, tried ? NearTried : pickGate, trackOk);
                if (pickGate == null) TryPendingMaterials(now, pl);   // only while every pickup gate is open (no menu, not down...)

                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                if (!dump)
                {
                    _frameMsSum += ms;
                    if (ms > _frameMsMax) _frameMsMax = ms;
                    _frames++;
                }
            }
            catch (Exception e)
            {
                if (++_updateErrors <= 20) Write($"update error: {e.GetType().Name}: {e.Message}");
                // also in the SharpPluginLoader log (WriteLog may be off), only for the first few errors
                if (_updateErrors <= 3) { try { Log.Warn($"[PickupAll] update error: {e.GetType().Name}: {e.Message}"); } catch { } }
            }
        }

        // only for the log, see FollowQuest
        public void OnQuestComplete(int questId) { try { Write($"quest complete {questId}"); } catch { } }
        public void OnQuestFail(int questId) { try { Write($"quest fail {questId}"); } catch { } }
        public void OnQuestAbandon(int questId) { try { Write($"quest abandon {questId}"); } catch { } }
        public void OnQuestReturn(int questId) { try { Write($"quest return {questId}"); } catch { } }
        public void OnQuestLeave(int questId) { try { Write($"quest leave {questId}"); } catch { } }
        public void OnQuestEnter(int questId) { try { Write($"quest enter {questId}"); } catch { } }
    }
}
