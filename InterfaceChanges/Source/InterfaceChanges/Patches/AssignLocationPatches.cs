using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Location drop-down at the top of the Assign tab (ii-architecture.md section 40).
    // Shared state: what the drop-down is set to. Not saved; resets to All when the
    // game starts. All is what vanilla shows (MainTabWindow_Assign.Pawns lists every
    // free colonist on every map and in every caravan, babies excluded).
    public static class AssignLocation
    {
        public enum Mode { All, ThisMap, Map, Caravan }

        public const float StripHeight = 34f;
        public static Mode Current = Mode.All;
        public static object Target;

        // The game the choice was made in, and the map "This map" last listed.
        // A static outlives a save load, so a new Game resets the choice to All;
        // a changed current map makes the This map list stale.
        private static Game game;
        private static Map listedMap;

        public static bool IsAssign(MainTabWindow_PawnTable window)
        {
            return window is MainTabWindow_Assign;
        }

        public static string Label()
        {
            switch (Current)
            {
                case Mode.ThisMap:
                    return "This map";
                case Mode.Map:
                    Map m = Target as Map;
                    return m != null && m.Parent != null ? m.Parent.LabelCap.ToString() : "All";
                case Mode.Caravan:
                    Caravan c = Target as Caravan;
                    return c != null ? c.LabelCap.ToString() : "All";
                default:
                    return "All";
            }
        }

        public static bool Keeps(Pawn p)
        {
            switch (Current)
            {
                case Mode.ThisMap:
                    return Find.CurrentMap != null && p.MapHeld == Find.CurrentMap;
                case Mode.Map:
                    return Target != null && p.MapHeld == Target;
                case Mode.Caravan:
                    return Target != null && CaravanOf(p) == Target;
                default:
                    return true;
            }
        }

        // CaravanUtility.GetCaravan only reads the pawn's direct holder, so a pawn
        // seated in a vehicle inside a caravan returns null. Walk the holders.
        private static Caravan CaravanOf(Pawn p)
        {
            for (IThingHolder h = p.ParentHolder; h != null; h = h.ParentHolder)
            {
                Caravan c = h as Caravan;
                if (c != null)
                {
                    return c;
                }
            }
            return null;
        }

        public static List<FloatMenuOption> BuildOptions(MainTabWindow_PawnTable window)
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>();
            options.Add(new FloatMenuOption("This map", () => Pick(window, Mode.ThisMap, null)));
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map map = maps[i];
                if (map.IsPlayerHome)
                {
                    options.Add(new FloatMenuOption(map.Parent.LabelCap.ToString(), () => Pick(window, Mode.Map, map)));
                }
            }
            List<Caravan> caravans = Find.WorldObjects.Caravans;
            for (int i = 0; i < caravans.Count; i++)
            {
                Caravan caravan = caravans[i];
                if (caravan.IsPlayerControlled)
                {
                    options.Add(new FloatMenuOption(caravan.LabelCap.ToString(), () => Pick(window, Mode.Caravan, caravan)));
                }
            }
            options.Add(new FloatMenuOption("All", () => Pick(window, Mode.All, null)));
            return options;
        }

        private static void Pick(MainTabWindow_PawnTable window, Mode mode, object target)
        {
            Current = mode;
            Target = target;
            listedMap = Find.CurrentMap;
            window.Notify_PawnsChanged();
            // The table only recaches on its next draw, so count from Pawns
            // (which runs the filter postfix) rather than the stale table list.
            IEnumerable<Pawn> pawns = Traverse.Create(window).Property("Pawns").GetValue<IEnumerable<Pawn>>();
            int n = 0;
            if (pawns != null)
            {
                foreach (Pawn p in pawns)
                {
                    n++;
                }
            }
            Logger.Info("Assign tab location set to " + Label() + ": " + n + " pawns listed.");
        }

        // A new game, or a map or caravan that no longer exists, falls back to
        // All. Returns true when the choice changed.
        public static bool ValidateTarget()
        {
            Mode before = Current;
            if (game != Verse.Current.Game)
            {
                game = Verse.Current.Game;
                Current = Mode.All;
                Target = null;
            }
            else if (Current == Mode.Map && !(Target is Map && Find.Maps.Contains((Map)Target)))
            {
                Current = Mode.All;
                Target = null;
            }
            else if (Current == Mode.Caravan && !(Target is Caravan && Find.WorldObjects.Caravans.Contains((Caravan)Target)))
            {
                Current = Mode.All;
                Target = null;
            }
            return Current != before;
        }

        // Called from the button prefix, once per frame while the Assign tab is
        // open: dirties the table when the choice fell back to All or when This
        // map is chosen and the player switched maps. No logging here.
        public static void RefreshIfStale(MainTabWindow_PawnTable window)
        {
            bool stale = ValidateTarget();
            if (Current == Mode.ThisMap && listedMap != Find.CurrentMap)
            {
                stale = true;
            }
            if (stale)
            {
                listedMap = Find.CurrentMap;
                window.Notify_PawnsChanged();
            }
        }
    }

    // Postfix on MainTabWindow_Assign.get_Pawns. MainTabWindow_Assign declares its
    // own Pawns override (verified DeclaredOnly, 2026-11-30), so the derived type is
    // patched. Narrows the list to the chosen place.
    [HarmonyPatch(typeof(MainTabWindow_Assign), "Pawns", MethodType.Getter)]
    public static class AssignLocationPawnsPatch
    {
        public static void Postfix(ref IEnumerable<Pawn> __result)
        {
            AssignLocation.ValidateTarget();
            if (AssignLocation.Current == AssignLocation.Mode.All)
            {
                return;
            }
            List<Pawn> kept = new List<Pawn>();
            foreach (Pawn p in __result)
            {
                if (AssignLocation.Keeps(p))
                {
                    kept.Add(p);
                }
            }
            __result = kept;
        }
    }

    // MainTabWindow_Assign declares no ExtraTopSpace, so the base getter is patched
    // (same reasoning as Search\AnimalSearchWindowPatches.cs). Opens the strip.
    [HarmonyPatch(typeof(MainTabWindow_PawnTable), "ExtraTopSpace", MethodType.Getter)]
    public static class AssignLocationSpacePatch
    {
        public static void Postfix(MainTabWindow_PawnTable __instance, ref float __result)
        {
            if (AssignLocation.IsAssign(__instance))
            {
                __result += AssignLocation.StripHeight;
            }
        }
    }

    // Prefix on the base DoWindowContents (Assign declares none): draws the button
    // before the table so control ids stay stable. Returns void; original runs.
    [HarmonyPatch(typeof(MainTabWindow_PawnTable), nameof(MainTabWindow_PawnTable.DoWindowContents))]
    public static class AssignLocationButtonPatch
    {
        public static void Prefix(MainTabWindow_PawnTable __instance, Rect rect)
        {
            if (!AssignLocation.IsAssign(__instance))
            {
                return;
            }
            AssignLocation.RefreshIfStale(__instance);
            Rect button = new Rect(rect.x, rect.y + 2f, 240f, 30f);
            if (Widgets.ButtonText(button, "Location: " + AssignLocation.Label() + " v"))
            {
                Find.WindowStack.Add(new FloatMenu(AssignLocation.BuildOptions(__instance)));
            }
        }
    }
}
