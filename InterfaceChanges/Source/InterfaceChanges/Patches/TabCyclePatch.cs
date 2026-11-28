using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Prefix on RimWorld.ShortcutKeys.ShortcutKeysOnGUI(), the only place the
    // NextColonist / PreviousColonist keys (< and >, default Comma and Period)
    // are read (verified by decompile 2026-11-25; called from UIRoot.UIRootOnGUI).
    // Vanilla steps only through the colonist bar, so in the Animals, Wildlife,
    // Prisoners and Raiders tabs the keys jumped to a colonist. While one of
    // those tabs is open this prefix instead steps through the pawn table's own
    // list (PawnTable.PawnsListForReading: sorted and filtered as shown),
    // wrapping around, selects and jumps the camera, and skips vanilla.
    // Any other tab, or no tab: untouched. One log line per key press.
    // See ii-architecture.md section 37.
    public static class TabCyclePatch
    {
        private static FieldInfo tableField;

        public static void Apply(Harmony harmony)
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(ShortcutKeys), "ShortcutKeysOnGUI");
            tableField = AccessTools.Field(typeof(MainTabWindow_PawnTable), "table");
            if (target == null || tableField == null)
            {
                Logger.Warning("TabCyclePatch: ShortcutKeys.ShortcutKeysOnGUI or MainTabWindow_PawnTable.table not found, < and > will not cycle tab pawns.");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(AccessTools.Method(typeof(TabCyclePatch), nameof(Prefix))));
            Logger.Info("TabCyclePatch applied to ShortcutKeys.ShortcutKeysOnGUI.");
        }

        // Returns false (skip vanilla) only when the key was handled here.
        public static bool Prefix()
        {
            if (Current.ProgramState != ProgramState.Playing || Event.current == null)
            {
                return true;
            }
            bool next = KeyBindingDefOf.NextColonist.KeyDownEvent;
            bool previous = !next && KeyBindingDefOf.PreviousColonist.KeyDownEvent;
            if (!next && !previous)
            {
                return true;
            }
            MainTabWindow_PawnTable window = Find.WindowStack.WindowOfType<MainTabWindow_PawnTable>();
            if (window == null || !IsOurs(window))
            {
                return true;
            }
            PawnTable table = tableField.GetValue(window) as PawnTable;
            List<Pawn> list = table == null ? null : table.PawnsListForReading;
            if (list == null || list.Count == 0)
            {
                Event.current.Use();
                return false;
            }
            // Same rule as vanilla: next steps from the last selected row, previous from the first.
            int index = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (Find.Selector.IsSelected(list[i]))
                {
                    index = i;
                    if (!next)
                    {
                        break;
                    }
                }
            }
            // The table caches its rows until something marks it dirty, so a row can be a pawn that has since died
            // or left the map; CameraJumper silently refuses an unspawned pawn, which left the selection unchanged
            // and every later press stuck on that same row. Step past such rows.
            int step = next ? 1 : -1;
            int to = index == -1 ? (next ? 0 : list.Count - 1) : GenMath.PositiveMod(index + step, list.Count);
            Pawn pawn = null;
            for (int tried = 0; tried < list.Count; tried++)
            {
                Pawn candidate = list[to];
                if (candidate != null && candidate.Spawned && !candidate.Dead)
                {
                    pawn = candidate;
                    break;
                }
                to = GenMath.PositiveMod(to + step, list.Count);
            }
            Event.current.Use();
            if (pawn == null)
            {
                return false;
            }
            CameraJumper.TryJumpAndSelect(pawn);
            Logger.Info("Tab cycle: " + (next ? "next" : "previous") + " in " + window.GetType().Name + " -> " + pawn.LabelShort + " (" + (to + 1) + " of " + list.Count + ").");
            return false;
        }

        private static bool IsOurs(MainTabWindow_PawnTable window)
        {
            return window is MainTabWindow_Animals
                || window is MainTabWindow_Wildlife
                || window is InterfaceChanges.Tabs.MainTabWindow_IcPawnTable;
        }
    }
}
