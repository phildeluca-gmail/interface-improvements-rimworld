using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using InterfaceChanges.Core;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Postfix on private static RimWorld.HealthCardUtility.GenerateSurgeryOption,
    // which builds one float-menu entry per recipe per body part when the
    // operation menu opens. For recipes that install a replacement part
    // (Recipe_InstallArtificialBodyPart / Recipe_InstallImplant) it appends
    // " (N)": matching items on the map minus queued bills of the same
    // recipe on every pawn on the map. Peg leg, wooden hand and wooden foot
    // get no count. ii-architecture.md section 44.
    // Applied by hand so a missing target is logged instead of thrown.
    public static class SurgeryUnassignedPartsPatch
    {
        // One summary line per menu opening (CLAUDE.md: per event, never per
        // def). The menu is built in one synchronous loop (index restarts at
        // 0), so the postfix gathers and HotkeyComponent.GameComponentOnGUI,
        // which runs after the window has drawn, calls FlushSummary.
        private const float RepeatWindowSeconds = 10f;
        private static bool pending;
        private static string pendingPawn;
        private static int pendingOptions;
        private static readonly HashSet<RecipeDef> pendingRecipes = new HashSet<RecipeDef>();
        private static int pendingUnassigned;
        private static int pendingWooden;
        private static string lastSummary;
        private static float lastSummaryTime = -1000f;

        public static void Apply(Harmony harmony)
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(HealthCardUtility), "GenerateSurgeryOption");
            if (target == null)
            {
                Logger.Warning("SurgeryUnassignedPartsPatch: HealthCardUtility.GenerateSurgeryOption not found, unassigned counts will not be shown.");
                return;
            }
            MethodInfo postfix = AccessTools.Method(typeof(SurgeryUnassignedPartsPatch), nameof(Postfix));
            harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            Logger.Info("SurgeryUnassignedPartsPatch applied to HealthCardUtility.GenerateSurgeryOption.");
        }

        public static void Postfix(FloatMenuOption __result, Pawn pawn, Thing thingForMedBills, RecipeDef recipe, int index)
        {
            try
            {
                if (__result == null || recipe == null || !InterfaceChangesMod.Settings.showUnassignedParts)
                {
                    return;
                }
                if (!(recipe.Worker is Recipe_InstallArtificialBodyPart) && !(recipe.Worker is Recipe_InstallImplant))
                {
                    return;
                }
                Map map = thingForMedBills?.MapHeld;
                if (map == null)
                {
                    return;
                }
                string who = pawn?.LabelShort ?? thingForMedBills.LabelShort;

                // Their item is wood, so a count would only be the wood in stock.
                string part = recipe.addsHediff?.defName;
                if (part == "PegLeg" || part == "WoodenHand" || part == "WoodenFoot")
                {
                    StartSummary(who, index);
                    pendingWooden++;
                    return;
                }

                int perBill;
                List<ThingDef> defs = InstalledItemDefs(recipe, out perBill);
                if (defs.Count == 0)
                {
                    return;
                }

                int items = CountItems(map, defs);
                int queued = CountQueued(map, recipe);
                int unassigned = Mathf.Max(0, items - queued * perBill);
                __result.Label = __result.Label + " (" + unassigned + ")";

                StartSummary(who, index);
                pendingOptions++;
                if (pendingRecipes.Add(recipe))
                {
                    // Each recipe's count once, though it may have one entry per part.
                    pendingUnassigned += unassigned;
                }
            }
            catch (System.Exception ex)
            {
                Logger.Warning("SurgeryUnassignedPartsPatch failed: " + ex.Message);
            }
        }

        // index is 0 only for the first entry of a fresh menu build, but a
        // non-install recipe may take index 0, so a new pawn or a pending flag
        // cleared by FlushSummary also starts a new menu.
        private static void StartSummary(string who, int index)
        {
            if (pending && index != 0 && pendingPawn == who)
            {
                return;
            }
            FlushSummary();
            pending = true;
            pendingPawn = who;
            pendingOptions = 0;
            pendingUnassigned = 0;
            pendingWooden = 0;
            pendingRecipes.Clear();
        }

        // The installed item. Install recipes inherit a medicine ingredient
        // from SurgeryInstallImplantBase (Hediffs_BodyParts_Base.xml), so
        // medicine defs are skipped or every herbal medicine would count as a
        // bionic arm. perBill is how many of the item one bill consumes.
        // Writes the pending menu summary, skipping it when the same pawn's
        // menu was reopened with identical numbers within RepeatWindowSeconds.
        public static void FlushSummary()
        {
            if (!pending)
            {
                return;
            }
            pending = false;
            string summary = "Operation menu for " + pendingPawn + ": " + pendingOptions + " install options annotated across "
                + pendingRecipes.Count + " recipes, " + pendingUnassigned + " unassigned parts in total, "
                + pendingWooden + " wooden part options left without a count.";
            float now = Time.realtimeSinceStartup;
            if (summary == lastSummary && now - lastSummaryTime < RepeatWindowSeconds)
            {
                lastSummaryTime = now;
                return;
            }
            lastSummary = summary;
            lastSummaryTime = now;
            Logger.Info(summary);
        }

        private static List<ThingDef> InstalledItemDefs(RecipeDef recipe, out int perBill)
        {
            var result = new List<ThingDef>();
            perBill = 1;
            if (recipe.ingredients == null)
            {
                return result;
            }
            for (int i = 0; i < recipe.ingredients.Count; i++)
            {
                IngredientCount ingredient = recipe.ingredients[i];
                if (ingredient?.filter == null)
                {
                    continue;
                }
                bool added = false;
                foreach (ThingDef def in ingredient.filter.AllowedThingDefs)
                {
                    if (def.IsMedicine || !recipe.IsIngredient(def))
                    {
                        continue;
                    }
                    added = true;
                    if (!result.Contains(def))
                    {
                        result.Add(def);
                    }
                }
                if (added)
                {
                    perBill = Mathf.Max(perBill, Mathf.RoundToInt(ingredient.GetBaseCount()));
                }
            }
            return result;
        }

        // Ground, stockpiles and shelves via the lister, plus pawn inventories
        // and the thing each pawn is carrying (a part being hauled to surgery
        // leaves the lister while its bill still counts as queued).
        private static int CountItems(Map map, List<ThingDef> defs)
        {
            int total = 0;
            for (int d = 0; d < defs.Count; d++)
            {
                List<Thing> things = map.listerThings.ThingsOfDef(defs[d]);
                for (int i = 0; i < things.Count; i++)
                {
                    total += things[i].stackCount;
                }
            }
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int p = 0; p < pawns.Count; p++)
            {
                Thing carried = pawns[p].carryTracker?.CarriedThing;
                if (carried != null && defs.Contains(carried.def))
                {
                    total += carried.stackCount;
                }
                if (pawns[p].inventory == null)
                {
                    continue;
                }
                ThingOwner<Thing> inv = pawns[p].inventory.innerContainer;
                for (int i = 0; i < inv.Count; i++)
                {
                    if (defs.Contains(inv[i].def))
                    {
                        total += inv[i].stackCount;
                    }
                }
            }
            return total;
        }

        // Queued bills of this exact recipe on every pawn on the map, suspended included.
        private static int CountQueued(Map map, RecipeDef recipe)
        {
            int count = 0;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int p = 0; p < pawns.Count; p++)
            {
                if (pawns[p].BillStack == null)
                {
                    continue;
                }
                List<Bill> bills = pawns[p].BillStack.Bills;
                for (int i = 0; i < bills.Count; i++)
                {
                    if (bills[i] is Bill_Medical && bills[i].recipe == recipe)
                    {
                        count++;
                    }
                }
            }
            return count;
        }
    }
}
