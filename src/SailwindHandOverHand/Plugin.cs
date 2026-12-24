using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SailwindHandOverHand
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.diamondminer99.handoverhand";
        public const string PluginName = "Sailwind Hand Over Hand";
        // BepInEx 5 parses this as a strict System.Version. No SemVer suffixes, or the plugin
        // silently fails to load with no error.
        public const string PluginVersion = "0.2.0";

        internal static ManualLogSource Log;

        private const string General = "1. General";
        private const string Load = "2. Load";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> RopeTails;
        internal static ConfigEntry<bool> RopeSwing;
        internal static ConfigEntry<bool> RopeFall;
        internal static ConfigEntry<bool> CrewHolds;
        internal static ConfigEntry<bool> HookLeads;
        internal static ConfigEntry<float> HandReach;
        internal static ConfigEntry<float> MaxWalkDistance;
        internal static ConfigEntry<float> TravelScale;
        internal static ConfigEntry<bool> ScrollHaul;
        internal static ConfigEntry<float> ScrollMeters;
        internal static ConfigEntry<bool> KeyHaul;
        internal static ConfigEntry<KeyCode> HaulKey;
        internal static ConfigEntry<float> HaulSpeed;
        internal static ConfigEntry<float> LoadMultiplier;
        internal static ConfigEntry<float> LoadFloor;
        internal static ConfigEntry<bool> WalkLoad;
        internal static ConfigEntry<float> RunPullThreshold;
        internal static ConfigEntry<float> RunRateGain;
        internal static ConfigEntry<float> HalyardDropSpeed;
        internal static ConfigEntry<float> FeedSpeed;
        internal static ConfigEntry<float> WinchQuickRelease;

        private void Awake()
        {
            Log = Logger;

            Enabled = Config.Bind(General, "Enabled", true,
                "Haul sail ropes by hand: left click a rope's coil or the rope lying on the deck to take hold of it. While the ropes are drawn (RopeTails), the winches keep their stock controls, mouse or keyboard. Turned off, ropes are worked only with their winches.");
            RopeTails = Config.Bind(General, "RopeTails", true,
                "Draw the rope past each winch as a round rope: coiled on the winch, in a heap at your feet while you haul, and coiled by hand with right click. Turned off, there is no rope to take hold of, and with the winch controls on mouse a click on a winch takes hold of its rope instead, with only the length in your hand drawn.");
            RopeSwing = Config.Bind(General, "RopeSwing", true,
                "Let the rope hanging from your hand swing as you move, as the boat rolls and in the wind, and let a coil in your hand or hanging free on a winch sway. A rope that goes taut as you walk quivers for a moment. Rope on the deck stays where it lies. Turned off, hanging rope keeps a fixed curve.");
            RopeFall = Config.Bind(General, "RopeFall", true,
                "Let a rope you let go of, a coil you drop, and a coil that comes off its winch fall to the deck. Turned off, it lies on the deck at once.");
            CrewHolds = Config.Bind(General, "CrewHolds", true,
                "With Sailwind Co-op and Sailwind Player Model, draw a rope a crewmate holds in their hands, lying where it lay and falling where they let it go. Turned off, Player Model draws a rope from the winch to their hand.");
            HookLeads = Config.Bind(General, "HookLeads", true,
                "Coil a rope and let go of right click while looking at an empty lamp hook on its boat, and the coil hangs there, the rope led to it along the deck from its winch, and worked from the hook. Turned off, every rope goes back to its winch and coils hang only on winches.");
            HandReach = Config.Bind(General, "HandReach", 0.6f, new ConfigDescription(
                "How far in front of your eyes your hand is, in meters. Rope comes in as this point moves away from where the rope leaves the deck, and goes out as it moves back toward it.",
                new AcceptableValueRange<float>(0.2f, 1.5f)));
            MaxWalkDistance = Config.Bind(General, "MaxWalkDistance", 12f, new ConfigDescription(
                "For a rope with no tail drawn (rope tails off, or a rope the mod cannot draw), the farthest your hand can get from where the rope leaves the deck, in meters, before you let go of it. A rope with its tail drawn goes as far as the rope reaches from where you hold it: once it is taut, walking a meter on lets go.",
                new AcceptableValueRange<float>(3f, 30f)));
            TravelScale = Config.Bind(General, "TravelScale", 0.6f, new ConfigDescription(
                "Scales how much rope you haul to move a sail from one end of its range to the other. Lower means fewer pulls.",
                new AcceptableValueRange<float>(0.1f, 3f)));
            ScrollHaul = Config.Bind(General, "ScrollHaul", true,
                "While you hold a rope, roll the mouse wheel toward you to haul it in hand over hand where you stand, and away from you to let it out, as with a mooring rope, no faster than HaulSpeed. The load slows hauling as it does by hand. Only in first person with nothing else in your hands, since the wheel zooms the ship camera and Player Model's follow view and works an item you carry.");
            ScrollMeters = Config.Bind(General, "ScrollMeters", 0.3f, new ConfigDescription(
                "How much rope one click of the mouse wheel hauls in or lets out, in meters (ScrollHaul). Under load a click hauls in less. However fast the wheel turns, the rope moves no faster than HaulSpeed.",
                new AcceptableValueRange<float>(0.05f, 2f)));
            KeyHaul = Config.Bind(General, "KeyHaul", false,
                "While you hold a rope, hold HaulKey to haul it in hand over hand where you stand, at a steady pace (HaulSpeed), until you let go of the key. The load slows it as it slows hauling by hand.");
            HaulKey = Config.Bind(General, "HaulKey", KeyCode.Mouse2,
                "The key held to haul in a rope where you stand (KeyHaul). Mouse2 is the middle mouse button.");
            HaulSpeed = Config.Bind(General, "HaulSpeed", 1f, new ConfigDescription(
                "How fast the mouse wheel (ScrollHaul) and HaulKey (KeyHaul) haul a rope in when nothing pulls it, and the most the wheel lets out, in meters of rope per second. The load slows hauling. The bigger the sail, the more rope there is to haul, so a small sail comes in quickly and a tall one is quicker on its winch.",
                new AcceptableValueRange<float>(0.1f, 3f)));

            LoadMultiplier = Config.Bind(Load, "LoadMultiplier", 1.25f, new ConfigDescription(
                "How much the load on a rope slows hauling it: your walk away from the winch once the rope is taut and coming in (WalkLoad), and how fast the rope follows your hand; for a rope with no tail drawn, the rope itself. At 1 it slows you the way it slows the stock winch. Higher is harder.",
                new AcceptableValueRange<float>(0f, 4f)));
            LoadFloor = Config.Bind(Load, "LoadFloor", 0.15f, new ConfigDescription(
                "The slowest hauling gets under any load, as a share of hauling with no load. This keeps a rope from locking in strong wind.",
                new AcceptableValueRange<float>(0.02f, 1f)));
            WalkLoad = Config.Bind(Load, "WalkLoad", true, new ConfigDescription(
                "Hauling a rope taken by its tail is slowed by its load: walking away from the winch once the rope is taut and coming in (not while it is slack), and how fast rope you pull in standing follows your hand. Off, rope comes in as fast as you walk or pull at any load."));
            RunPullThreshold = Config.Bind(Load, "RunPullThreshold", 1f, new ConfigDescription(
                "How hard the wind has to pull a sheet or brace before right click lets it run faster than FeedSpeed, and before it goes out with your hand as you move toward its winch (a rope taken by its tail), roughly in meters per second of wind across the sail. At or below it, right click also casts a brace or jib sheet off. Halyards always run.",
                new AcceptableValueRange<float>(0f, 20f)));
            RunRateGain = Config.Bind(Load, "RunRateGain", 0.8f, new ConfigDescription(
                "How fast a sheet or brace runs with right click, in meters per second for each meter per second of pull past RunPullThreshold, on top of FeedSpeed. It never runs faster than five times the stock winch at full speed.",
                new AcceptableValueRange<float>(0.05f, 5f)));
            HalyardDropSpeed = Config.Bind(Load, "HalyardDropSpeed", 10f, new ConfigDescription(
                "How fast a sail comes down when right click lets its halyard run, in meters of the sail's height per second. A strong wind slows it to two thirds of this. It has no other top speed.",
                new AcceptableValueRange<float>(0.5f, 10f)));
            FeedSpeed = Config.Bind(Load, "FeedSpeed", 0.5f, new ConfigDescription(
                "How fast right click feeds a sheet or brace out by hand when nothing pulls it, in meters of rope per second.",
                new AcceptableValueRange<float>(0.05f, 3f)));
            WinchQuickRelease = Config.Bind(Load, "WinchQuickRelease", 1f, new ConfigDescription(
                "How fast holding Shift on a winch lets its rope out, as a share of the winch's fastest crank. The game's own is 2; at 1 the winch is the slower, steady way to let a rope go and right click on the rope the quick one.",
                new AcceptableValueRange<float>(0.25f, 2f)));

            var runner = new GameObject("SailwindHandOverHandRunner");
            runner.AddComponent<Runner>();
            DontDestroyOnLoad(runner);

            var harmony = new Harmony(PluginGuid);
            if (!WinchPatches.Install(harmony))
            {
                Log.LogWarning("Every winch keeps its stock controls this session.");
                return;
            }
            WalkPatches.Install(harmony);
            Tails.InstallSaving(harmony);

            Log.LogInfo(PluginName + " " + PluginVersion + " loaded.");
        }
    }
}
