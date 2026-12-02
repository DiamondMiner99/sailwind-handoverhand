using System;
using System.Collections.Generic;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Fail open. An exception inside this mod is logged once per place it happened, the mod stops driving the rope it
    /// held, and the winch it came from goes back to its stock controls for the rest of the session. An exception with
    /// no winch to blame sends every winch back.
    /// </summary>
    internal static class Faults
    {
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly HashSet<int> StockWinches = new HashSet<int>();

        internal static bool StoodDown { get; private set; }

        internal static bool IsStock(GPButtonRopeWinch winch)
        {
            return StoodDown || StockWinches.Contains(winch.GetInstanceID());
        }

        internal static void Report(string where, Exception e, GPButtonRopeWinch winch)
        {
            try
            {
                if (!ReferenceEquals(winch, null))
                {
                    bool first = StockWinches.Add(winch.GetInstanceID());
                    // A winch destroyed with its boat has no name to read.
                    string name = "a winch that is gone";
                    try
                    {
                        if (winch != null) name = winch.name;
                    }
                    catch
                    {
                    }
                    // The fault once, and a line for each further winch it takes.
                    if (Logged.Contains(where) && first)
                        Plugin.Log.LogError("Failed again while " + where + ": " + name + " has its stock controls for the rest of this session. " + e.GetType().Name + ": " + e.Message);
                    LogOnce(where, e, "That winch (" + name + ") has its stock controls for the rest of this session.");
                }
                else
                {
                    StoodDown = true;
                    LogOnce(where, e, "Every winch has its stock controls for the rest of this session.");
                }
            }
            catch
            {
                StoodDown = true;
            }
            Grip.ForceEnd();
        }

        internal static void LogOnce(string where, Exception e, string consequence = null)
        {
            if (!Logged.Add(where)) return;
            Plugin.Log.LogError("Failed while " + where + ". " + (consequence ?? "") + "\n" + e);
        }
    }
}
