using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using InterfaceChanges.Utility;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Dialogs
{
    // The shared worker list window, ii-architecture.md section 45.
    // Bench mode: opened by right-clicking a selected bench; each row has
    // Normal / Prioritize / * buttons. Bill mode: opened from a bill's
    // Worker dropdown; a row click sets the bill's pawn restriction.
    public class Dialog_WorkerList : Window
    {
        private enum Mode { Bench, Bill }
        private enum SortKey { Name, Skill, Passion, Map, Priority }

        private class Row
        {
            public Pawn pawn;
            public string name;
            public int kind;        // 0 colonist, 1 slave, 2 mech
            public int skill = -1;  // -1 = no skill for this work
            public Passion passion;
            public string map;
            public bool onBenchMap;
            public int priority;
            public int section;     // 0 assigned, 1 can do not assigned, 2 never does
            public string reason;   // null = can be used now
            public string jobText;
            public bool forced;
            public bool star;
        }

        private static readonly string[] SectionNames = { "Assigned to this work", "Can do, not assigned", "Never does" };
        private static readonly string[] PassionFilterNames = { "Any passion", "Passion minor or major", "Passion major" };

        private readonly Mode mode;
        private readonly Thing bench;
        private readonly IBillGiver giver;
        private readonly Bill_Production bill;
        private readonly WorkGiverDef giverDef;
        private readonly SkillDef skillDef;
        private readonly Map benchMap;
        private readonly List<Row> allRows = new List<Row>();
        private List<Row> shown = new List<Row>();

        private bool filterThisMap = true;
        private bool filterColonists = true;
        private bool filterSlaves = true;
        private bool filterMechs = true;
        private int minSkill;
        private string minSkillBuffer = "0";
        private int passionFilter;
        private string search = "";
        private SortKey sortKey;
        private bool sortAscending = true;
        private bool neverFolded = true;
        private Vector2 scroll;
        private int lastLiveFrame = -1000;
        private bool picked;
        private List<FloatMenuOption> groupOptions = new List<FloatMenuOption>();
        private string closeNote = "closed with the X, Escape, the Close button, or a click outside";

        public override Vector2 InitialSize
        {
            get { return new Vector2(900f, 620f); }
        }

        private Dialog_WorkerList(Mode mode, Thing bench, Bill_Production bill)
        {
            this.mode = mode;
            this.bench = bench;
            this.bill = bill;
            giver = bench as IBillGiver;
            benchMap = bench.MapHeld;
            giverDef = giver != null ? BillUtility.GetWorkgiver(giver) : null;
            if (mode == Mode.Bill)
            {
                skillDef = bill.recipe.workSkill;
            }
            else
            {
                Bill first = giver.BillStack.Bills.FirstOrDefault(b => b.ShouldDoNow() && b.recipe.workSkill != null);
                skillDef = first != null ? first.recipe.workSkill : null;
            }
            sortKey = skillDef != null ? SortKey.Skill : SortKey.Name;
            sortAscending = skillDef == null;
            forcePause = false;
            doCloseX = true;
            draggable = true;
            resizeable = true;
            closeOnAccept = false;
            // Bill mode sits on top of the bill's Details window, which closes on
            // an outside click and absorbs input: without the same two flags a
            // click on Details would bury this window and then close Details.
            closeOnClickedOutside = mode == Mode.Bill;
            absorbInputAroundWindow = mode == Mode.Bill;
        }

        // Called from the right-click patch. Logs and tells the player when
        // there is nothing to show, so a click is never silent.
        public static void OpenForBench(Thing bench)
        {
            IBillGiver g = bench as IBillGiver;
            if (g == null || bench.MapHeld == null)
            {
                return;
            }
            if (!g.BillStack.Bills.Any(b => b.ShouldDoNow()))
            {
                Logger.Tell("Worker list: " + bench.LabelShort + " has no bill to do right now.", new LookTargets(bench));
                return;
            }
            if (BillUtility.GetWorkgiver(g) == null)
            {
                Logger.Warning("Worker list: no work giver found for " + bench.LabelShort + ", window not opened.");
                return;
            }
            CloseExisting();
            var window = new Dialog_WorkerList(Mode.Bench, bench, null);
            window.Rebuild();
            Find.WindowStack.Add(window);
            Logger.Info("Worker list opened for bench " + bench.LabelShort + ": " + window.shown.Count + " of " + window.allRows.Count
                + " pawns shown, " + window.allRows.Count(r => r.reason != null) + " greyed; open bills: "
                + string.Join(", ", g.BillStack.Bills.Where(b => b.ShouldDoNow()).Select(b => b.LabelCap.ToString()).ToArray()) + ".");
        }

        // Called from the bill's Worker button (WorkerListPatches.GeneratorPrefix).
        // groupOptions are vanilla's own "Any worker / Any slave / ..." entries.
        // Returns false when the window could not be opened, so vanilla's list shows.
        public static bool OpenForBill(Bill_Production bill, List<FloatMenuOption> groupOptions)
        {
            Thing t = bill?.billStack?.billGiver as Thing;
            if (t == null || t.MapHeld == null)
            {
                Logger.Warning("Worker list: the bill has no bill giver on a map, window not opened.");
                return false;
            }
            if (BillUtility.GetWorkgiver(bill.billStack.billGiver) == null)
            {
                Logger.Warning("Worker list: no work giver found for " + t.LabelShort + ", window not opened.");
                return false;
            }
            CloseExisting();
            var window = new Dialog_WorkerList(Mode.Bill, t, bill);
            window.groupOptions = groupOptions ?? new List<FloatMenuOption>();
            window.Rebuild();
            Find.WindowStack.Add(window);
            Logger.Info("Worker list opened for bill '" + bill.LabelCap + "' on " + t.LabelShort + ": " + window.shown.Count + " of "
                + window.allRows.Count + " pawns shown, " + window.allRows.Count(r => r.reason != null) + " greyed; kind buttons: "
                + string.Join(", ", window.groupOptions.Select(o => o.Label).ToArray()) + "; now: " + CurrentRestrictionLabel(bill) + ".");
            return true;
        }

        // The label vanilla puts on the Worker button for this bill's restriction.
        private static string CurrentRestrictionLabel(Bill_Production bill)
        {
            if (bill.PawnRestriction != null) return bill.PawnRestriction.LabelShortCap;
            if (ModsConfig.IdeologyActive && bill.SlavesOnly) return "AnySlave".Translate();
            if (ModsConfig.BiotechActive && bill.recipe.mechanitorOnlyRecipe) return "AnyMechanitor".Translate();
            if (ModsConfig.BiotechActive && bill.MechsOnly) return "AnyMech".Translate();
            if (ModsConfig.BiotechActive && bill.NonMechsOnly) return "AnyNonMech".Translate();
            return "AnyWorker".Translate();
        }

        // One shared window: a new open replaces any worker list still showing.
        private static void CloseExisting()
        {
            Dialog_WorkerList old = Find.WindowStack.WindowOfType<Dialog_WorkerList>();
            if (old != null)
            {
                old.closeNote = "replaced by a newly opened worker list";
                old.Close(false);
            }
        }

        public override void PostClose()
        {
            base.PostClose();
            if (!picked)
            {
                Logger.Info("Worker list for " + bench.LabelShort + " ended without a choice: " + closeNote + ".");
            }
        }

        private IEnumerable<Pawn> CandidatePawns()
        {
            var seen = new HashSet<Pawn>();
            foreach (Pawn p in PawnsFinder.AllMaps_FreeColonists)
            {
                if (seen.Add(p)) yield return p;
            }
            foreach (Pawn p in PawnsFinder.AllMaps_SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if ((p.IsSlaveOfColony || p.IsColonyMech) && seen.Add(p)) yield return p;
            }
        }

        // Full rebuild: opened, Refresh button. The work-possible check
        // (HasJobOnThing) can search for ingredients, so it runs here and
        // never per frame.
        private void Rebuild()
        {
            allRows.Clear();
            WorkTypeDef workType = giverDef.workType;
            WorkGiver_Scanner scanner = giverDef.Worker as WorkGiver_Scanner;
            List<Bill> openBills = giver.BillStack.Bills.Where(b => b.ShouldDoNow()).ToList();
            foreach (Pawn p in CandidatePawns())
            {
                var row = new Row { pawn = p, name = p.LabelShortCap };
                row.kind = p.IsSlaveOfColony ? 1 : (p.RaceProps.IsMechanoid ? 2 : 0);
                row.onBenchMap = p.MapHeld == benchMap;
                row.map = p.MapHeld != null && p.MapHeld.Parent != null ? p.MapHeld.Parent.LabelCap.ToString() : "caravan";
                if (skillDef != null && p.skills != null)
                {
                    SkillRecord rec = p.skills.GetSkill(skillDef);
                    row.skill = rec.TotallyDisabled ? -1 : rec.Level;
                    row.passion = rec.passion;
                }
                bool disabled = p.WorkTypeIsDisabled(workType);
                // EverWork: GetPriority on uninitialised work settings logs an
                // error and initialises them as a side effect.
                row.priority = (!disabled && p.workSettings != null && p.workSettings.EverWork) ? p.workSettings.GetPriority(workType) : 0;
                row.section = disabled ? 2 : (row.priority == 0 ? 1 : 0);
                if (mode == Mode.Bench)
                {
                    row.reason = BenchReason(p, row, disabled, workType, scanner, openBills);
                }
                else if (disabled)
                {
                    row.reason = "will never do " + workType.gerundLabel;
                }
                else if (ModsConfig.BiotechActive && bill.recipe.mechanitorOnlyRecipe && !MechanitorUtility.IsMechanitor(p))
                {
                    // Vanilla's dropdown lists only mechanitors for this recipe;
                    // here the others go last, with the pawns who never can.
                    row.section = 2;
                    row.reason = "is not a mechanitor";
                }
                allRows.Add(row);
            }
            UpdateLive();
            ApplyFilters();
        }

        private string BenchReason(Pawn p, Row row, bool disabled, WorkTypeDef workType, WorkGiver_Scanner scanner, List<Bill> openBills)
        {
            if (disabled) return "will never do " + workType.gerundLabel;
            if (!row.onBenchMap) return "is on another map";
            if (p.Dead || !p.Spawned) return "is not on the map";
            if (p.Downed) return "is downed";
            if (p.Drafted) return "is drafted";
            if (p.InMentalState) return "is in a mental state";
            if (row.priority == 0) return "is not assigned to " + workType.gerundLabel;
            bool anyAllowed = false;
            foreach (Bill b in openBills)
            {
                try
                {
                    if (b.PawnAllowedToStartAnew(p)
                        && (b.recipe.requiredGiverWorkType == null || b.recipe.requiredGiverWorkType == workType)
                        && b.recipe.FirstSkillRequirementPawnDoesntSatisfy(p) == null)
                    {
                        anyAllowed = true;
                        break;
                    }
                }
                catch { }
            }
            if (!anyAllowed) return "none of the " + openBills.Count + " open bill(s) allows this pawn (restriction or skill)";
            try
            {
                Pawn before = FloatMenuMakerMap.makingFor;
                FloatMenuMakerMap.makingFor = p;
                try
                {
                    if (scanner == null || !scanner.HasJobOnThing(p, bench, true))
                    {
                        return "cannot start a job there now (ingredients, reachability or a reservation)";
                    }
                }
                finally
                {
                    FloatMenuMakerMap.makingFor = before;
                }
            }
            catch (Exception ex)
            {
                return "could not be checked: " + ex.Message;
            }
            return null;
        }

        // Cheap per-pawn text, refreshed twice a second while the window is open.
        private void UpdateLive()
        {
            lastLiveFrame = Time.frameCount;
            foreach (Row r in allRows)
            {
                Job job = r.pawn.CurJob;
                r.forced = job != null && job.playerForced;
                r.star = DnblBridge.IsOnStarOrder(r.pawn);
                string text = "idle";
                if (job != null)
                {
                    try { text = job.GetReport(r.pawn).CapitalizeFirst(); }
                    catch { text = job.def.defName; }
                }
                r.jobText = text;
            }
        }

        private void ApplyFilters()
        {
            IEnumerable<Row> q = allRows.Where(r =>
                (!filterThisMap || r.onBenchMap)
                && (r.kind == 0 ? filterColonists : (r.kind == 1 ? filterSlaves : filterMechs))
                && (search.NullOrEmpty() || r.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                && (skillDef == null || ((minSkill <= 0 || r.skill >= minSkill)
                    && (passionFilter == 0 || (passionFilter == 1 && r.passion != Passion.None) || (passionFilter == 2 && r.passion == Passion.Major)))));
            Func<Row, IComparable> key;
            switch (sortKey)
            {
                case SortKey.Skill: key = r => r.skill; break;
                case SortKey.Passion: key = r => (int)r.passion; break;
                case SortKey.Map: key = r => r.map; break;
                case SortKey.Priority: key = r => r.priority == 0 ? 99 : r.priority; break;
                default: key = r => r.name; break;
            }
            var ordered = sortAscending ? q.OrderBy(r => r.section).ThenBy(key) : q.OrderBy(r => r.section).ThenByDescending(key);
            shown = ordered.ToList();
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (bench == null || bench.Destroyed || !bench.Spawned)
            {
                closeNote = "the bench is gone";
                Close();
                return;
            }
            if (mode == Mode.Bill && bill.DeletedOrDereferenced)
            {
                closeNote = "the bill was deleted";
                Close();
                return;
            }
            if (Time.frameCount - lastLiveFrame > 30)
            {
                UpdateLive();
            }

            Text.Font = GameFont.Medium;
            string title = mode == Mode.Bench
                ? "Workers for " + bench.LabelShortCap
                : "Worker for bill: " + bill.LabelCap;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 200f, 32f), title);
            Text.Font = GameFont.Small;

            float y = 34f;
            if (mode == Mode.Bill)
            {
                string current = CurrentRestrictionLabel(bill);
                Widgets.Label(new Rect(inRect.width - 300f, 6f, 300f, 26f), "Now: " + current);
                // Vanilla's own kind-of-worker entries, run through their own actions.
                float bx = 0f;
                foreach (FloatMenuOption option in groupOptions)
                {
                    string label = option.Label;
                    float w = Mathf.Max(100f, Text.CalcSize(label).x + 24f);
                    Rect br = new Rect(bx, y, w, 26f);
                    bx += w + 6f;
                    if (label == current) Widgets.DrawHighlightSelected(br);
                    if (Widgets.ButtonText(br, label))
                    {
                        option.action();
                        Logger.Info("Worker list: bill '" + bill.LabelCap + "' on " + bench.LabelShort + " set to '" + label + "' (was '" + current + "').");
                        picked = true;
                        Close();
                        return;
                    }
                }
                y += 32f;
            }
            else
            {
                if (Widgets.ButtonText(new Rect(inRect.width - 196f, 4f, 96f, 26f), "Refresh"))
                {
                    Rebuild();
                }
                if (Widgets.ButtonText(new Rect(inRect.width - 96f, 4f, 96f, 26f), "Close"))
                {
                    Close();
                    return;
                }
            }

            // Filter row.
            bool changed = false;
            float x = 0f;
            changed |= Check(ref x, y, "On this map", 110f, ref filterThisMap);
            changed |= Check(ref x, y, "Colonists", 90f, ref filterColonists);
            changed |= Check(ref x, y, "Slaves", 70f, ref filterSlaves);
            changed |= Check(ref x, y, "Mechs", 70f, ref filterMechs);
            if (skillDef != null)
            {
                Widgets.Label(new Rect(x, y, 90f, 26f), "Min " + skillDef.skillLabel.ToLower());
                x += 90f;
                int before = minSkill;
                Widgets.TextFieldNumeric(new Rect(x, y, 44f, 26f), ref minSkill, ref minSkillBuffer, 0f, 20f);
                x += 50f;
                changed |= before != minSkill;
                if (Widgets.ButtonText(new Rect(x, y, 170f, 26f), PassionFilterNames[passionFilter]))
                {
                    passionFilter = (passionFilter + 1) % PassionFilterNames.Length;
                    changed = true;
                }
                x += 176f;
            }
            string newSearch = Widgets.TextField(new Rect(inRect.width - 150f, y, 150f, 26f), search);
            if (newSearch != search)
            {
                search = newSearch;
                changed = true;
            }
            if (search.NullOrEmpty() && Event.current.type == EventType.Repaint)
            {
                GUI.color = Color.grey;
                Widgets.Label(new Rect(inRect.width - 144f, y + 2f, 140f, 24f), "name search");
                GUI.color = Color.white;
            }
            y += 32f;

            // Column layout.
            const float nameW = 130f, skillW = 50f, passionW = 60f, mapW = 90f, prioW = 44f;
            float buttonsW = mode == Mode.Bench ? (DnblBridge.Available ? 3 * 78f : 2 * 78f) : 78f;
            float jobW = inRect.width - 16f - nameW - skillW - passionW - mapW - prioW - buttonsW - 6f;

            // Sortable header.
            float hx = 0f;
            changed |= Header(ref hx, y, nameW, "Name", SortKey.Name);
            Widgets.Label(new Rect(hx, y, jobW, 24f), "Doing now");
            hx += jobW;
            changed |= Header(ref hx, y, skillW, skillDef != null ? skillDef.skillLabel.CapitalizeFirst() : "Skill", SortKey.Skill);
            changed |= Header(ref hx, y, passionW, "Passion", SortKey.Passion);
            changed |= Header(ref hx, y, mapW, "Map", SortKey.Map);
            changed |= Header(ref hx, y, prioW, "Prio", SortKey.Priority);
            y += 26f;
            if (changed)
            {
                ApplyFilters();
            }

            // Rows, grouped into sections.
            Rect outRect = new Rect(0f, y, inRect.width, inRect.height - y);
            const float rowH = 28f, headH = 24f;
            float height = 0f;
            for (int s = 0; s < 3; s++)
            {
                int n = shown.Count(r => r.section == s);
                if (n == 0) continue;
                height += headH + ((s == 2 && neverFolded) ? 0f : n * rowH);
            }
            Rect view = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(height, 10f));
            Widgets.BeginScrollView(outRect, ref scroll, view);
            float cy = 0f;
            for (int s = 0; s < 3; s++)
            {
                var rows = shown.Where(r => r.section == s).ToList();
                if (rows.Count == 0) continue;
                Rect head = new Rect(0f, cy, view.width, headH);
                Widgets.DrawLightHighlight(head);
                string arrow = s == 2 ? (neverFolded ? "[+] " : "[-] ") : "";
                Widgets.Label(new Rect(4f, cy, view.width, headH), arrow + SectionNames[s] + " (" + rows.Count + ")");
                if (s == 2 && Widgets.ButtonInvisible(head)) neverFolded = !neverFolded;
                cy += headH;
                if (s == 2 && neverFolded) continue;
                foreach (Row r in rows)
                {
                    DrawRow(new Rect(0f, cy, view.width, rowH), r, nameW, jobW, skillW, passionW, mapW, prioW);
                    cy += rowH;
                }
            }
            Widgets.EndScrollView();
        }

        private bool Check(ref float x, float y, string label, float w, ref bool value)
        {
            bool before = value;
            Widgets.CheckboxLabeled(new Rect(x, y, w, 26f), label, ref value);
            x += w + 4f;
            return before != value;
        }

        private bool Header(ref float x, float y, float w, string label, SortKey key)
        {
            Rect r = new Rect(x, y, w, 24f);
            x += w;
            string suffix = sortKey == key ? (sortAscending ? " ^" : " v") : "";
            Widgets.Label(r, label + suffix);
            if (Mouse.IsOver(r)) Widgets.DrawHighlight(r);
            if (Widgets.ButtonInvisible(r))
            {
                if (sortKey == key) sortAscending = !sortAscending;
                else { sortKey = key; sortAscending = key == SortKey.Name || key == SortKey.Map || key == SortKey.Priority; }
                return true;
            }
            return false;
        }

        private void DrawRow(Rect row, Row r, float nameW, float jobW, float skillW, float passionW, float mapW, float prioW)
        {
            bool grey = r.reason != null;
            if (mode == Mode.Bill && bill.PawnRestriction == r.pawn) Widgets.DrawHighlightSelected(row);
            else if (Mouse.IsOver(row)) Widgets.DrawHighlight(row);
            GUI.color = grey ? Color.grey : Color.white;
            float x = row.x;
            Widgets.Label(new Rect(x + 4f, row.y + 3f, nameW - 4f, 24f), r.name);
            if (Widgets.ButtonInvisible(new Rect(x, row.y, nameW, row.height)) && r.pawn.Spawned)
            {
                CameraJumper.TryJump(r.pawn);
            }
            x += nameW;

            string tags = (r.forced ? "[forced] " : "") + (r.star ? "[* order] " : "");
            Rect jobRect = new Rect(x, row.y + 3f, jobW - 4f, 24f);
            if (r.forced) GUI.color = grey ? Color.grey : new Color(1f, 0.75f, 0.3f);
            Widgets.Label(jobRect, tags + r.jobText);
            GUI.color = grey ? Color.grey : Color.white;
            if (Mouse.IsOver(jobRect)) TooltipHandler.TipRegion(jobRect, tags + r.jobText);
            x += jobW;

            Widgets.Label(new Rect(x, row.y + 3f, skillW, 24f), r.skill >= 0 ? r.skill.ToString() : "-");
            x += skillW;
            Widgets.Label(new Rect(x, row.y + 3f, passionW, 24f), r.passion == Passion.Major ? "Major" : (r.passion == Passion.Minor ? "Minor" : "-"));
            x += passionW;
            Widgets.Label(new Rect(x, row.y + 3f, mapW, 24f), r.map);
            x += mapW;
            Widgets.Label(new Rect(x, row.y + 3f, prioW, 24f), r.priority == 0 ? "-" : r.priority.ToString());
            x += prioW;
            GUI.color = Color.white;

            if (mode == Mode.Bench)
            {
                if (ModeButton(ref x, row, "Normal", r, "do the bill at its usual priority, after its current job")) Act(r, "normal");
                if (ModeButton(ref x, row, "Prioritize", r, "drop other work and do the bill now (forced)")) Act(r, "prioritized");
                if (DnblBridge.Available && ModeButton(ref x, row, "*", r, "Do Not Be Lazy order: keep working this bench until its bills end (hold the queue key to queue it)")) Act(r, "*");
            }
            else
            {
                bool disabled = r.reason != null;
                Rect b = new Rect(x, row.y + 1f, 74f, 26f);
                if (Widgets.ButtonText(b, bill.PawnRestriction == r.pawn ? "Chosen" : "Choose", true, true, !disabled) && !disabled)
                {
                    Pick(r);
                }
                if (disabled) TooltipHandler.TipRegion(b, r.name + " " + r.reason);
            }
        }

        private bool ModeButton(ref float x, Rect row, string label, Row r, string tip)
        {
            Rect b = new Rect(x, row.y + 1f, 74f, 26f);
            x += 78f;
            bool enabled = r.reason == null;
            bool clicked = Widgets.ButtonText(b, label, true, true, enabled);
            TooltipHandler.TipRegion(b, enabled ? tip : r.name + " " + r.reason);
            return clicked && enabled;
        }

        private void Pick(Row r)
        {
            bill.SetPawnRestriction(r.pawn);
            Logger.Info("Worker list: " + r.pawn.LabelShort + " chosen as worker for bill '" + bill.LabelCap + "' on " + bench.LabelShort + ".");
            picked = true;
            Close();
        }

        private void Act(Row r, string how)
        {
            Pawn pawn = r.pawn;
            string head = "Worker list: " + pawn.LabelShort + ", " + how + ", bench " + bench.LabelShort + " (" + giverDef.defName + "): ";
            WorkGiver_Scanner scanner = giverDef.Worker as WorkGiver_Scanner;
            // The greying was computed at open or Refresh; the pawn may have
            // died, left, been drafted or downed since.
            string now = pawn.Dead || pawn.Destroyed || !pawn.Spawned || pawn.Map != bench.Map ? "is no longer on the bench's map"
                : pawn.Downed ? "is downed" : pawn.Drafted ? "is drafted" : pawn.InMentalState ? "is in a mental state" : null;
            if (now != null)
            {
                Refused(head + "refused: the pawn " + now + " (press Refresh).", pawn);
                return;
            }
            if (how == "*")
            {
                bool queue = KeyBindingDefOf.QueueOrder.IsDownEvent;
                string why;
                if (DnblBridge.BeginBenchOrder(pawn, (Thing)giver, giverDef, queue, out why))
                {
                    Finish(head + (why != null ? "Do Not Be Lazy order " + why : "Do Not Be Lazy order started" + (queue ? " (queue key held)" : "")) + ".", pawn, true);
                }
                else
                {
                    Refused(head + "refused: " + why + ".", pawn);
                }
                return;
            }
            if (scanner == null)
            {
                Refused(head + "refused: the work giver is not a scanner.", pawn);
                return;
            }
            bool forced = how == "prioritized";
            Job job;
            Pawn before = FloatMenuMakerMap.makingFor;
            FloatMenuMakerMap.makingFor = pawn;
            try
            {
                job = scanner.JobOnThing(pawn, bench, forced);
            }
            finally
            {
                FloatMenuMakerMap.makingFor = before;
            }
            if (job == null)
            {
                Refused(head + "refused: the bench gave no job (no ingredients, no reachable spot, reserved, or no allowed bill).", pawn);
                return;
            }
            string jobText = job.def.defName + (job.bill != null ? " bill '" + job.bill.LabelCap + "'" : "");
            if (forced)
            {
                // Same call vanilla's "Prioritize doing X" entry makes (fact 3).
                if (pawn.jobs.TryTakeOrderedJobPrioritizedWork(job, scanner, bench.Position))
                {
                    Finish(head + "prioritized job taken, forced: " + jobText + ".", pawn, true);
                }
                else
                {
                    Refused(head + "refused: the pawn would not take the forced job " + jobText + ".", pawn);
                }
                return;
            }
            // Normal: queued, unforced. The think tree's queued-job node
            // starts it when the pawn's current job ends (Q187.1-A).
            job.workGiverDef = giverDef;
            if (!job.TryMakePreToilReservations(pawn, true))
            {
                pawn.ClearReservationsForJob(job);
                Refused(head + "refused: the pawn could not reserve for " + jobText + ".", pawn);
                return;
            }
            Job current = pawn.jobs.curJob;
            pawn.jobs.jobQueue.EnqueueLast(job, JobTag.Misc);
            string behind;
            if (current == null)
            {
                behind = "queued; the pawn has no job so it starts now";
                pawn.jobs.CheckForJobOverride_NewTemp(0f, false);
            }
            else if (current.def.isIdle || pawn.mindState.IsIdle)
            {
                behind = "queued; the pawn was idle (" + current.def.defName + ") so that job was ended and it starts now";
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
            else
            {
                behind = "queued behind " + current.def.defName;
            }
            Finish(head + "job " + jobText + " " + behind + ", not forced.", pawn, true);
        }

        private void Finish(string logLine, Pawn pawn, bool close)
        {
            Logger.Info(logLine);
            picked = true;
            if (close) Close();
        }

        private void Refused(string logLine, Pawn pawn)
        {
            Logger.Tell(logLine.Replace("Worker list: ", ""), new LookTargets(pawn));
        }
    }
}
