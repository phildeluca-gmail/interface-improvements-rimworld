using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using InterfaceChanges.Core;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Postfix on RimWorld.Bill_Medical.PawnAllowedToStartAnew(Pawn), the
    // override every operation bill goes through. WorkGiver_DoBill calls it
    // for each bill on both the automatic scan and a forced right-click
    // order, and a false result there moves on to the next bill. When the
    // doctor's Medicine skill is below the colony-wide minimum the postfix
    // turns true into false and sets JobFailReason, so the forced menu entry
    // is greyed with "Cannot <bill>: Medicine 4, minimum 8" (vanilla's own
    // UnderAllowedSkill refusal works the same way). ii-architecture.md
    // section 47. Applied by hand so a missing target is logged.
    public static class MinSurgerySkillPatch
    {
        // The number last applied. Compared with the setting when the
        // settings window closes; a raise then interrupts running surgery.
        private static int appliedLimit;

        // False when the patch target was missing: nothing is refused then, so
        // nothing may be ended either (the job would only be given again).
        private static bool hooked;

        // The setting is shared by all saves, so it can have been raised since
        // the loaded game was saved; the first poll after a load checks that.
        private static bool loadCheckPending;

        private static readonly List<Pawn> tmpDoctors = new List<Pawn>();

        // Refusals already logged: one line per bill for automatic work (key
        // AutomaticKey), one per bill and doctor for a player order. Cleared
        // when the number changes or a game is loaded; deleted bills dropped.
        private const int AutomaticKey = -1;
        private static readonly Dictionary<Bill, HashSet<int>> refusalLogged = new Dictionary<Bill, HashSet<int>>();

        // Exemption verdict per recipe; workers are fixed after load.
        private static readonly Dictionary<RecipeDef, bool> exemptCache = new Dictionary<RecipeDef, bool>();

        public static void Apply(Harmony harmony)
        {
            appliedLimit = InterfaceChangesMod.Settings.minSurgerySkill;
            MethodInfo target = AccessTools.DeclaredMethod(typeof(Bill_Medical), "PawnAllowedToStartAnew", new[] { typeof(Pawn) });
            if (target == null)
            {
                Logger.Warning("MinSurgerySkillPatch: Bill_Medical.PawnAllowedToStartAnew not found, the minimum surgery skill will not apply.");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(MinSurgerySkillPatch), nameof(Postfix))));
            hooked = true;
            Logger.Info("MinSurgerySkillPatch applied to Bill_Medical.PawnAllowedToStartAnew (minimum " + appliedLimit + ").");
        }

        // Not surgery for this setting: administering a drug, other ingestible
        // or usable item (Recipe_AdministerIngestible, Recipe_AdministerUsableItem
        // and anything derived, so modded "Administer X" recipes are covered),
        // euthanizing (Recipe_ExecuteByCut, vanilla Euthanize) and anesthetizing
        // (vanilla Anesthetize, a plain Recipe_Surgery with no worker of its own).
        public static bool IsExempt(RecipeDef recipe)
        {
            if (recipe == null)
            {
                return true;
            }
            if (exemptCache.TryGetValue(recipe, out bool exempt))
            {
                return exempt;
            }
            RecipeWorker worker = recipe.Worker;
            exempt = worker is Recipe_AdministerIngestible
                || worker is Recipe_AdministerUsableItem
                || worker is Recipe_ExecuteByCut
                || recipe.defName == "Anesthetize";
            exemptCache[recipe] = exempt;
            return exempt;
        }

        // Same level vanilla compares in Bill.PawnAllowedToStartAnew.
        // False when the pawn has no skills and is not a colony mech.
        private static bool TryGetMedicineLevel(Pawn pawn, out int level)
        {
            level = 0;
            if (pawn.skills != null)
            {
                level = pawn.skills.GetSkill(SkillDefOf.Medicine).Level;
                return true;
            }
            if (pawn.IsColonyMech)
            {
                level = pawn.RaceProps.mechFixedSkillLevel;
                return true;
            }
            return false;
        }

        public static void Postfix(Bill_Medical __instance, Pawn pawn, ref bool __result)
        {
            if (!__result)
            {
                return;
            }
            try
            {
                int limit = InterfaceChangesMod.Settings.minSurgerySkill;
                if (limit <= 0 || pawn == null || IsExempt(__instance.recipe) || !TryGetMedicineLevel(pawn, out int level) || level >= limit)
                {
                    return;
                }
                __result = false;
                // Menus (vanilla's, Do Not Be Lazy's, the worker list) set
                // makingFor; nothing reads the reason during a work scan, so
                // no text is built there.
                bool forced = FloatMenuMakerMap.makingFor == pawn;
                if (forced)
                {
                    JobFailReason.Is("Medicine " + level + ", minimum " + limit, __instance.Label);
                }
                if (!refusalLogged.TryGetValue(__instance, out HashSet<int> logged))
                {
                    refusalLogged.RemoveAll(pair => pair.Key.DeletedOrDereferenced);
                    logged = new HashSet<int>();
                    refusalLogged[__instance] = logged;
                }
                if (logged.Add(forced ? pawn.thingIDNumber : AutomaticKey))
                {
                    Logger.Info("SURGERY-REFUSED " + pawn.LabelShort + " (" + MapName(pawn.MapHeld) + ", Medicine " + level
                        + ") may not start '" + __instance.recipe.defName + "' on " + PatientName(__instance)
                        + ": minimum surgery skill is " + limit + (forced
                            ? " (player order). Logged once for this doctor and bill."
                            : " (automatic work). Logged once for this bill, other doctors below the minimum are refused too."));
                }
            }
            catch (System.Exception e)
            {
                Logger.Warning("MinSurgerySkillPatch postfix failed, surgery left as vanilla decided: " + e.Message);
            }
        }

        // Called from InterfaceChangesMod.WriteSettings, which RimWorld runs
        // when the settings window closes (Dialog_ModSettings.PreClose), so a
        // drag of the slider causes no interruption until then.
        public static void NotifySettingsClosed()
        {
            int now = InterfaceChangesMod.Settings.minSurgerySkill;
            if (now == appliedLimit)
            {
                return;
            }
            int old = appliedLimit;
            appliedLimit = now;
            refusalLogged.Clear();
            Logger.Info("MIN-SURGERY-SKILL changed " + old + " -> " + now + (now == 0 ? " (no limit)." : "."));
            if (now > old && hooked && Current.ProgramState == ProgramState.Playing)
            {
                EndBelow(now, "minimum surgery skill raised " + old + " -> " + now, true);
            }
        }

        // From HotkeyComponent.FinalizeInit, once per started or loaded game.
        public static void NotifyGameLoaded()
        {
            refusalLogged.Clear();
            loadCheckPending = true;
        }

        // From HotkeyComponent every 60 ticks. Catches surgery jobs that were
        // started without PawnAllowedToStartAnew being asked again: a queued
        // step Do Not Be Lazy held during a pause and gave back, another mod
        // calling StartJob. A surgery whose work has begun is left alone
        // (a skill that decays meanwhile does not stop it), except on the
        // first poll after a load.
        public static void Poll()
        {
            bool loaded = loadCheckPending;
            loadCheckPending = false;
            if (hooked && appliedLimit > 0)
            {
                EndBelow(appliedLimit, loaded ? "game loaded with the minimum surgery skill at " + appliedLimit
                    : "started without the skill check, minimum surgery skill is " + appliedLimit, loaded);
            }
        }

        // Takes queued non-exempt surgery off every doctor below the limit, then
        // ends the one being done (queue first, or ending the current job would
        // start the queued one). JobQueue.RemoveAll releases the queued job's
        // reservations. Vanilla cost of EndCurrentJob(InterruptForced):
        // carried ingredients are dropped near the doctor, reservations are
        // released, parts already placed at the bench stay there, and
        // ingredients are only consumed when the surgery finishes. The one
        // exception: Bill_Medical.Notify_BillWorkStarted, when the work toil
        // begins, destroys one medicine and anesthetizes the patient, and
        // every restart destroys another. That medicine is put back beside the
        // patient here; the anesthetic is left to wear off.
        private static void EndBelow(int limit, string reason, bool includeStarted)
        {
            foreach (Map map in Find.Maps)
            {
                tmpDoctors.Clear();
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                {
                    if (HasSurgeryJob(pawn) && TryGetMedicineLevel(pawn, out int level) && level < limit)
                    {
                        tmpDoctors.Add(pawn);
                    }
                }
                foreach (Pawn doctor in tmpDoctors)
                {
                    try
                    {
                        EndSurgeryOf(doctor, map, reason, includeStarted);
                    }
                    catch (System.Exception e)
                    {
                        Logger.Warning("MinSurgerySkillPatch could not end the surgery of " + doctor.LabelShort + ": " + e.Message);
                    }
                }
                tmpDoctors.Clear();
            }
        }

        private static void EndSurgeryOf(Pawn doctor, Map map, string reason, bool includeStarted)
        {
            TryGetMedicineLevel(doctor, out int level);
            string who = doctor.LabelShort + " (" + MapName(map) + ", Medicine " + level + ")";
            doctor.jobs.jobQueue.RemoveAll(doctor, job =>
            {
                if (!IsLimitedSurgery(job))
                {
                    return false;
                }
                Bill_Medical queued = (Bill_Medical)job.bill;
                Logger.Info("SURGERY-UNQUEUED " + who + " on " + PatientName(queued) + ", '" + queued.recipe.defName + "': reason, " + reason + ".");
                return true;
            });
            if (!IsLimitedSurgery(doctor.CurJob) || (!includeStarted && WorkHasBegun(doctor)))
            {
                return;
            }
            Bill_Medical bill = (Bill_Medical)doctor.CurJob.bill;
            string patient = PatientName(bill);
            string refund = RefundMedicine(doctor, bill);
            doctor.jobs.EndCurrentJob(JobCondition.InterruptForced);
            Logger.Info("SURGERY-INTERRUPTED " + who + " on " + patient + ", '" + bill.recipe.defName + "': reason, " + reason + ". " + refund);
        }

        private static bool IsLimitedSurgery(Job job)
        {
            return job != null && job.def == JobDefOf.DoBill && job.bill is Bill_Medical bill && !IsExempt(bill.recipe);
        }

        private static bool HasSurgeryJob(Pawn pawn)
        {
            if (pawn.jobs == null)
            {
                return false;
            }
            if (IsLimitedSurgery(pawn.jobs.curJob))
            {
                return true;
            }
            JobQueue queue = pawn.jobs.jobQueue;
            for (int i = 0; i < queue.Count; i++)
            {
                if (IsLimitedSurgery(queue[i].job))
                {
                    return true;
                }
            }
            return false;
        }

        // True in the toil made by Toils_Recipe.DoRecipeWork, whose start runs
        // Notify_BillWorkStarted. Not billStartTick: Common Sense counts that
        // up in its own cleaning toil before the work toil.
        private static bool WorkHasBegun(Pawn doctor)
        {
            return doctor.jobs.curDriver is JobDriver_DoBill driver && driver.CurToilString == "DoRecipeWork";
        }

        private static string RefundMedicine(Pawn doctor, Bill_Medical bill)
        {
            // Before the work toil consumedInitialMedicineDef is a leftover of an
            // earlier interrupted attempt, not something this attempt used.
            if (!WorkHasBegun(doctor) || bill.consumedInitialMedicineDef == null)
            {
                return "No medicine consumed.";
            }
            Thing giver = bill.billStack?.billGiver as Thing;
            Map map = giver?.MapHeld;
            if (giver == null || map == null)
            {
                return "Medicine " + bill.consumedInitialMedicineDef.defName + " already consumed; patient not on a map, not refunded.";
            }
            ThingDef def = bill.consumedInitialMedicineDef;
            Thing medicine = ThingMaker.MakeThing(def);
            medicine.stackCount = 1;
            GenPlace.TryPlaceThing(medicine, giver.PositionHeld, map, ThingPlaceMode.Near);
            bill.consumedInitialMedicineDef = null;
            return "Consumed " + def.defName + " put back near the patient.";
        }

        private static string PatientName(Bill_Medical bill)
        {
            Thing giver = bill.billStack?.billGiver as Thing;
            Pawn pawn = giver as Pawn ?? (giver as Corpse)?.InnerPawn;
            return pawn != null ? pawn.LabelShort : (giver?.LabelShort ?? "unknown");
        }

        private static string MapName(Map map)
        {
            return map == null ? "no map" : (map.Parent?.LabelCap ?? "map " + map.Index);
        }
    }
}
