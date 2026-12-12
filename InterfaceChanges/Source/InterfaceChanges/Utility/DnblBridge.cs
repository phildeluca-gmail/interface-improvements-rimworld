using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Utility
{
    // Reaches Do Not Be Lazy by reflection only (ii-architecture.md section
    // 45, fact 7). No compile-time reference, no DLL in lib\. Every member
    // below was read from RimWorld-DoNotBeLazy\...\Components\SweepManager.cs
    // on 2026-12-12: public class DoNotBeLazy.Components.SweepManager : MapComponent,
    // public void BeginSweep(List<Pawn>, LocalTargetInfo, WorkGiverDef, bool),
    // public bool TryGetActiveSweep(Pawn, out SweepOrder), public static string LastClickKeys.
    public static class DnblBridge
    {
        private static bool resolved;
        private static Type sweepManagerType;
        private static MethodInfo beginSweep;
        private static MethodInfo tryGetActiveSweep;
        private static FieldInfo lastClickKeys;
        private static FieldInfo queuedOrders;

        // How many orders Do Not Be Lazy holds queued for the pawn; -1 unknown.
        private static int QueuedCount(object mgr, Pawn pawn)
        {
            try
            {
                var dict = queuedOrders?.GetValue(mgr) as System.Collections.IDictionary;
                if (dict == null)
                {
                    return -1;
                }
                var list = dict.Contains(pawn) ? dict[pawn] as System.Collections.ICollection : null;
                return list != null ? list.Count : 0;
            }
            catch
            {
                return -1;
            }
        }

        // False when Do Not Be Lazy is not loaded; the "*" button is then hidden.
        public static bool Available
        {
            get
            {
                Resolve();
                return sweepManagerType != null && beginSweep != null && tryGetActiveSweep != null;
            }
        }

        private static void Resolve()
        {
            if (resolved)
            {
                return;
            }
            resolved = true;
            try
            {
                sweepManagerType = AccessTools.TypeByName("DoNotBeLazy.Components.SweepManager");
                if (sweepManagerType == null)
                {
                    Logger.Info("Worker list: Do Not Be Lazy is not loaded, the * button is hidden.");
                    return;
                }
                beginSweep = AccessTools.Method(sweepManagerType, "BeginSweep",
                    new[] { typeof(System.Collections.Generic.List<Pawn>), typeof(LocalTargetInfo), typeof(WorkGiverDef), typeof(bool) });
                tryGetActiveSweep = AccessTools.Method(sweepManagerType, "TryGetActiveSweep");
                lastClickKeys = AccessTools.Field(sweepManagerType, "LastClickKeys");
                // private Dictionary<Pawn, List<SweepOrder>> queuedOrders: where a
                // shift-queued order sits. Optional; without it a queued order
                // is reported as not started.
                queuedOrders = AccessTools.Field(sweepManagerType, "queuedOrders");
                if (beginSweep == null || tryGetActiveSweep == null)
                {
                    Logger.Warning("Worker list: Do Not Be Lazy is loaded but SweepManager.BeginSweep or TryGetActiveSweep was not found, the * button is hidden.");
                }
                else
                {
                    Logger.Info("Worker list: Do Not Be Lazy found, the * button is offered.");
                }
            }
            catch (Exception ex)
            {
                sweepManagerType = null;
                Logger.Warning("Worker list: looking up Do Not Be Lazy failed, the * button is hidden: " + ex.Message);
            }
        }

        private static object ManagerFor(Map map)
        {
            if (map == null || sweepManagerType == null)
            {
                return null;
            }
            return map.GetComponent(sweepManagerType);
        }

        // True when the pawn holds an active Do Not Be Lazy * order.
        public static bool IsOnStarOrder(Pawn pawn)
        {
            if (!Available || pawn == null)
            {
                return false;
            }
            try
            {
                object mgr = ManagerFor(pawn.MapHeld);
                if (mgr == null)
                {
                    return false;
                }
                object[] args = new object[] { pawn, null };
                return (bool)tryGetActiveSweep.Invoke(mgr, args);
            }
            catch
            {
                return false;
            }
        }

        // Gives the pawn a * order on the bench. Returns true when the pawn
        // holds an active or queued order afterwards; why says what happened
        // when it does not (DNBL's own log has the detail).
        public static bool BeginBenchOrder(Pawn pawn, Thing bench, WorkGiverDef giver, bool queueOrder, out string why)
        {
            why = null;
            if (!Available)
            {
                why = "Do Not Be Lazy is not loaded";
                return false;
            }
            object mgr = ManagerFor(bench.MapHeld);
            if (mgr == null)
            {
                why = "Do Not Be Lazy has no sweep manager on this map";
                return false;
            }
            int queuedBefore = QueuedCount(mgr, pawn);
            try
            {
                if (lastClickKeys != null)
                {
                    lastClickKeys.SetValue(null, "Worker list window (Interface Improvements)");
                }
                var pawns = new System.Collections.Generic.List<Pawn> { pawn };
                beginSweep.Invoke(mgr, new object[] { pawns, new LocalTargetInfo(bench), giver, queueOrder });
            }
            catch (Exception ex)
            {
                why = "Do Not Be Lazy threw: " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message);
                return false;
            }
            finally
            {
                if (lastClickKeys != null)
                {
                    lastClickKeys.SetValue(null, null);
                }
            }
            if (queueOrder && queuedBefore >= 0 && QueuedCount(mgr, pawn) > queuedBefore)
            {
                why = "queued behind the pawn's current Do Not Be Lazy order";
                return true;
            }
            if (IsOnStarOrder(pawn))
            {
                return true;
            }
            // A shift-queued order sits in DNBL's queue, not in its active list.
            why = queueOrder
                ? "Do Not Be Lazy took no active order for the pawn (it may be queued behind its current order; see the Do Not Be Lazy log lines)"
                : "Do Not Be Lazy started no order for the pawn (no job on the bench for it; see the Do Not Be Lazy log lines)";
            return false;
        }
    }
}
