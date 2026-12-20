using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Boarding
{
    // Boarding status for the selected vehicle's info box (ii-architecture.md
    // section 51). Vehicle Framework is reached by reflection only: Vehicles.dll
    // is never referenced, no type of it is named at compile time, and when it
    // is absent Active stays false and nothing else here runs.
    //
    // Read off the decompiled 1.5 Vehicles.dll (Workshop 3014915404, 2026-12-19):
    //   - Vehicles.VehiclePawn : Pawn; public List<Pawn> AllPawnsAboard.
    //   - A direct "Enter" order and the caravan boarding toil both run job
    //     "Board" (JobDriver_Board), target A = the vehicle.
    //   - Downed pawns are carried by job "CarryPawnToVehicle" (target A = the
    //     downed pawn, target B = the vehicle).
    //   - Either job can also sit in the pawn's job queue: a shift-queued order,
    //     or an order given while the current job cannot be interrupted.
    //   - The roping and slave-gathering stages (jobs RopeAnimalToVehicle and
    //     PrepareCaravan_GatherDownedPawns) are never added to the caravan's
    //     state graph, so prisoners, slaves and animals walk aboard on "Board".
    //   - Vehicles.LordJob_FormAndSendVehicles keeps the caravan's seat list in
    //     the protected field Dictionary<Pawn, AssignedSeat> vehicleAssigned;
    //     AssignedSeat has public fields "vehicle" and "handler". A pawn in that
    //     list that is not aboard and not walking to board yet is shown as
    //     waiting. A null handler means the pawn walks beside the vehicle and
    //     never boards. Downed pawns are not in the lord's ownedPawns, only in
    //     the lord job's public List<Pawn> downedPawns.
    // Vehicle Framework writes no boarding text in the info box itself (its
    // passengers list is the Passengers tab), so nothing here repeats it.
    public static class VehicleBoarding
    {
        private const string BoardJobName = "Board";
        private const string CarryJobName = "CarryPawnToVehicle";
        private const float RefreshSeconds = 1f;
        // Characters of names per list. The pane shows four to five lines of
        // roughly 55 characters and scrolls; the rest wraps onto further lines.
        private const int OnTheWayBudget = 240;
        private const int OtherBudget = 120;

        private static bool resolved;
        private static bool active;
        private static bool failed;
        private static Type vehicleType;
        private static PropertyInfo aboardProp;
        private static Type formLordType;
        private static FieldInfo assignedField;
        private static FieldInfo seatVehicleField;
        private static FieldInfo seatHandlerField;
        private static FieldInfo downedField;

        private class Entry
        {
            public float time;
            public string text;
        }

        private static readonly Dictionary<int, Entry> cache = new Dictionary<int, Entry>();

        public static Type VehicleType
        {
            get
            {
                Resolve();
                return vehicleType;
            }
        }

        public static bool Active
        {
            get
            {
                Resolve();
                return active && !failed;
            }
        }

        public static bool IsVehicle(Thing t)
        {
            return Active && t != null && vehicleType.IsInstanceOfType(t);
        }

        // Resolved once. One log line says what was found.
        private static void Resolve()
        {
            if (resolved)
            {
                return;
            }
            resolved = true;
            string message;
            try
            {
                message = ResolveCore();
            }
            catch (Exception e)
            {
                active = false;
                message = "boarding status is off, resolving Vehicle Framework failed: " + e.Message;
            }
            Logger.Info("Boarding status: " + message);
        }

        // Sets the handles and returns the one line to log. Kept apart from
        // Resolve so it can be run outside the game against a loaded or an
        // absent Vehicles.dll.
        private static string ResolveCore()
        {
            vehicleType = AccessTools.TypeByName("Vehicles.VehiclePawn");
            if (vehicleType == null)
            {
                active = false;
                return "Vehicle Framework not loaded, feature off.";
            }
            aboardProp = AccessTools.Property(vehicleType, "AllPawnsAboard");
            if (aboardProp == null || !typeof(IEnumerable).IsAssignableFrom(aboardProp.PropertyType))
            {
                active = false;
                return "VehiclePawn.AllPawnsAboard not found, feature off.";
            }
            active = true;

            formLordType = AccessTools.TypeByName("Vehicles.LordJob_FormAndSendVehicles");
            assignedField = formLordType != null ? AccessTools.Field(formLordType, "vehicleAssigned") : null;
            Type seatType = null;
            if (assignedField != null && typeof(IDictionary).IsAssignableFrom(assignedField.FieldType)
                && assignedField.FieldType.IsGenericType)
            {
                Type[] args = assignedField.FieldType.GetGenericArguments();
                seatType = args.Length == 2 ? args[1] : null;
            }
            seatVehicleField = seatType != null ? AccessTools.Field(seatType, "vehicle") : null;
            seatHandlerField = seatType != null ? AccessTools.Field(seatType, "handler") : null;
            downedField = formLordType != null ? AccessTools.Field(formLordType, "downedPawns") : null;
            if (seatVehicleField == null || seatHandlerField == null || downedField == null)
            {
                assignedField = null;
                return "found VehiclePawn.AllPawnsAboard; the caravan seat list was not found, pawns assigned a seat but not yet walking are not shown.";
            }
            return "found VehiclePawn.AllPawnsAboard and the caravan seat list.";
        }

        // The lines for the info box, or null. Cached about once a second per
        // vehicle; the pane asks every frame.
        public static string StatusText(Pawn vehicle)
        {
            float now = Time.realtimeSinceStartup;
            if (cache.TryGetValue(vehicle.thingIDNumber, out Entry entry) && now - entry.time < RefreshSeconds)
            {
                return entry.text;
            }
            string text;
            try
            {
                text = Build(vehicle);
            }
            catch (Exception e)
            {
                failed = true;
                Logger.Warning("Boarding status is off after an error: " + e);
                return null;
            }
            if (cache.Count > 16)
            {
                cache.Clear();
            }
            cache[vehicle.thingIDNumber] = new Entry { time = now, text = text };
            return text;
        }

        private static string Build(Pawn vehicle)
        {
            List<string> aboard = new List<string>();
            HashSet<Pawn> seen = new HashSet<Pawn>();
            foreach (object o in (IEnumerable)aboardProp.GetValue(vehicle, null))
            {
                if (o is Pawn p && seen.Add(p))
                {
                    aboard.Add(p.LabelShort);
                }
            }

            List<string> onTheWay = new List<string>();
            List<string> waiting = new List<string>();
            Map map = vehicle.Map;
            if (map != null)
            {
                IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < spawned.Count; i++)
                {
                    Pawn p = spawned[i];
                    if (p == vehicle)
                    {
                        continue;
                    }
                    Pawn boarder = BoarderOf(p, p.CurJob, vehicle, out string note);
                    if (boarder != null && seen.Add(boarder))
                    {
                        onTheWay.Add(boarder.LabelShort + note);
                    }
                    JobQueue queue = p.jobs != null ? p.jobs.jobQueue : null;
                    for (int q = 0; queue != null && q < queue.Count; q++)
                    {
                        boarder = BoarderOf(p, queue[q].job, vehicle, out note);
                        if (boarder != null && seen.Add(boarder))
                        {
                            waiting.Add(boarder.LabelShort + " (queued)");
                        }
                    }
                }

                if (assignedField != null)
                {
                    List<Lord> lords = map.lordManager.lords;
                    for (int i = 0; i < lords.Count; i++)
                    {
                        Lord lord = lords[i];
                        if (lord.LordJob == null || !formLordType.IsInstanceOfType(lord.LordJob))
                        {
                            continue;
                        }
                        IDictionary seats = assignedField.GetValue(lord.LordJob) as IDictionary;
                        if (seats == null)
                        {
                            continue;
                        }
                        List<Pawn> downed = downedField.GetValue(lord.LordJob) as List<Pawn>;
                        foreach (DictionaryEntry de in seats)
                        {
                            Pawn p = de.Key as Pawn;
                            if (p == null || de.Value == null || p.Dead
                                || seatHandlerField.GetValue(de.Value) == null
                                || (!lord.ownedPawns.Contains(p) && (downed == null || !downed.Contains(p))))
                            {
                                continue;
                            }
                            if (seatVehicleField.GetValue(de.Value) == (object)vehicle && seen.Add(p))
                            {
                                waiting.Add(p.LabelShort);
                            }
                        }
                    }
                }
            }

            // On the way first, so it is what shows without scrolling.
            StringBuilder sb = new StringBuilder();
            if (onTheWay.Count > 0)
            {
                sb.Append("On the way ").Append(onTheWay.Count);
                AppendNames(sb, onTheWay, OnTheWayBudget);
                sb.Append("\n");
            }
            sb.Append("Aboard ").Append(aboard.Count);
            AppendNames(sb, aboard, OtherBudget);
            if (waiting.Count > 0)
            {
                sb.Append("\nWaiting ").Append(waiting.Count);
                AppendNames(sb, waiting, OtherBudget);
            }
            return sb.ToString();
        }

        // The pawn this job puts aboard the vehicle: the worker, or the downed
        // pawn being carried. Null when the job is not a boarding job for it.
        private static Pawn BoarderOf(Pawn worker, Job job, Pawn vehicle, out string note)
        {
            note = "";
            if (job == null || job.def == null)
            {
                return null;
            }
            if (job.def.defName == BoardJobName && job.targetA.Thing == vehicle)
            {
                return worker;
            }
            if (job.def.defName == CarryJobName && job.targetB.Thing == vehicle)
            {
                note = " (carried)";
                return job.targetA.Thing as Pawn;
            }
            return null;
        }

        // ": A, B, C", at least one name, then as many as fit the budget and
        // "+N more" for the rest.
        private static void AppendNames(StringBuilder sb, List<string> names, int budget)
        {
            int used = 0;
            for (int i = 0; i < names.Count; i++)
            {
                used += names[i].Length + 2;
                if (i > 0 && used > budget)
                {
                    sb.Append(" +").Append(names.Count - i).Append(" more");
                    return;
                }
                sb.Append(i == 0 ? ": " : ", ").Append(names[i]);
            }
        }
    }
}
