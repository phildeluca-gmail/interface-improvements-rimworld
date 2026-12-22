using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Colonist bar: only the group of the map on screen shows its people; every other group
    // (other maps, caravans) is collapsed to one entry with no pawn and drawn as a labelled box.
    // ii-architecture.md section 55 (Q215.1-A). Three patches, applied by hand:
    //   1. Prefix (priority First) on ColonistBarDrawLocsFinder.CalculateDrawLocs(List, out float, int):
    //      vanilla calls it at the end of CheckRecacheEntries, so the entries are cached and the layout
    //      is not yet computed. The other groups' entries are replaced by one Entry(null, map, group),
    //      which vanilla supports for a map with no colonists. Nothing runs per frame.
    //   2. Postfix on ColonistBarColonistDrawer.DrawGroupFrame(int): draws the box and its label.
    //   3. Prefix on ColonistBarColonistDrawer.HandleGroupFrameClicks(int): only for a collapsed caravan
    //      box (vanilla's click on a map box already works); vanilla would jump to a null pawn.
    public static class ColonistBarCollapsePatch
    {
        private class Box
        {
            public int index;
            public string label;
            public string tip;
            public Map map;
            public Pawn firstPawn;
            public int count;
            public Rect rect;
        }

        private static readonly Dictionary<int, Box> boxes = new Dictionary<int, Box>();
        private static FieldInfo entriesField;
        private static FieldInfo reorderField;
        private static MethodInfo frameRect;
        // Fixed size in screen pixels, whatever the bar scale: a five-character label in the Small font with padding.
        private const float MinBoxW = 52f;
        private const float MinBoxH = 40f;
        private const float BoxGap = 2f;
        private static bool drawWarned;
        private static bool layoutWarned;
        private static bool recacheWarned;
        private static string lastLogKey = "";

        public static void Apply(Harmony harmony)
        {
            entriesField = AccessTools.Field(typeof(ColonistBar), "cachedEntries");
            reorderField = AccessTools.Field(typeof(ColonistBar), "cachedReorderableGroups");
            frameRect = AccessTools.DeclaredMethod(typeof(ColonistBarColonistDrawer), "GroupFrameRect");
            MethodInfo calc = AccessTools.Method(typeof(ColonistBarDrawLocsFinder), "CalculateDrawLocs",
                new Type[] { typeof(List<Vector2>), typeof(float).MakeByRefType(), typeof(int) });
            MethodInfo frame = AccessTools.DeclaredMethod(typeof(ColonistBarColonistDrawer), "DrawGroupFrame");
            MethodInfo clicks = AccessTools.DeclaredMethod(typeof(ColonistBarColonistDrawer), "HandleGroupFrameClicks");
            if (entriesField == null || reorderField == null || frameRect == null || calc == null || frame == null || clicks == null)
            {
                Logger.Warning("ColonistBarCollapsePatch: a colonist bar method or field was not found, the collapsed boxes are off.");
                return;
            }
            harmony.Patch(calc, prefix: new HarmonyMethod(typeof(ColonistBarCollapsePatch), nameof(CollapsePrefix)) { priority = Priority.First });
            harmony.Patch(calc, postfix: new HarmonyMethod(typeof(ColonistBarCollapsePatch), nameof(LayoutPostfix)));
            harmony.Patch(frame, prefix: new HarmonyMethod(typeof(ColonistBarCollapsePatch), nameof(FramePrefix)));
            harmony.Patch(clicks, prefix: new HarmonyMethod(typeof(ColonistBarCollapsePatch), nameof(ClicksPrefix)));
            Logger.Info("ColonistBarCollapsePatch applied to CalculateDrawLocs (prefix, postfix), DrawGroupFrame and HandleGroupFrameClicks.");
        }

        public static void NoteCheckboxChanged(bool on)
        {
            Logger.Info("Colonist bar: only the map on screen shows its people is now " + (on ? "on" : "off") + ".");
            if (Current.ProgramState == ProgramState.Playing)
            {
                Find.ColonistBar?.MarkColonistsDirty();
            }
        }

        // ---- recache ------------------------------------------------------

        public static void CollapsePrefix()
        {
            try
            {
                boxes.Clear();
                InterfaceChanges.Core.InterfaceChangesSettings settings = InterfaceChanges.Core.InterfaceChangesMod.Settings;
                ColonistBar bar = Find.ColonistBar;
                Map current = Find.CurrentMap;
                if (settings == null || !settings.collapseOtherBarGroups || bar == null || current == null)
                {
                    return;
                }
                List<ColonistBar.Entry> entries = (List<ColonistBar.Entry>)entriesField.GetValue(bar);
                int keep = -1;
                int maxGroup = -1;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (keep < 0 && entries[i].map == current)
                    {
                        keep = entries[i].group;
                    }
                    maxGroup = Math.Max(maxGroup, entries[i].group);
                }
                if (keep < 0 || maxGroup < 1)
                {
                    return;
                }

                List<ColonistBar.Entry> result = new List<ColonistBar.Entry>(entries.Count);
                HashSet<string> used = new HashSet<string>();
                List<Box> order = new List<Box>();
                for (int i = 0; i < entries.Count; i++)
                {
                    ColonistBar.Entry e = entries[i];
                    if (e.group == keep)
                    {
                        result.Add(e);
                        continue;
                    }
                    Box box;
                    if (!boxes.TryGetValue(e.group, out box))
                    {
                        box = new Box { index = result.Count, map = e.map };
                        boxes[e.group] = box;
                        order.Add(box);
                        result.Add(new ColonistBar.Entry(null, e.map, e.group));
                    }
                    if (e.pawn != null)
                    {
                        box.count++;
                        if (box.firstPawn == null)
                        {
                            box.firstPawn = e.pawn;
                        }
                    }
                }

                // Labels in the bar's left-to-right order, so duplicates count up from the left.
                StringBuilder key = new StringBuilder();
                foreach (Box box in order)
                {
                    string name = box.map != null
                        ? (box.map.Parent != null ? box.map.Parent.LabelCap.ToString() : "Map " + box.map.uniqueID)
                        : (box.firstPawn != null && box.firstPawn.GetCaravan() != null ? box.firstPawn.GetCaravan().LabelCap.ToString() : "Travelling group");
                    box.label = Abbreviate(name, used);
                    box.tip = name + "\n" + box.count + (box.count == 1 ? " person" : " people") + "\nClick to go there.";
                    key.Append(box.label).Append('=').Append(name).Append(';');
                }

                entries.Clear();
                entries.AddRange(result);
                List<int> reorder = (List<int>)reorderField.GetValue(bar);
                while (reorder.Count > entries.Count)
                {
                    reorder.RemoveAt(reorder.Count - 1);
                }
                if (key.ToString() != lastLogKey)
                {
                    lastLogKey = key.ToString();
                    Logger.Info("Colonist bar: people drawn for map " + current.uniqueID + " only; other groups collapsed to boxes: " + lastLogKey);
                }
            }
            catch (Exception e)
            {
                boxes.Clear();
                if (!recacheWarned)
                {
                    recacheWarned = true;
                    Logger.Warning("Colonist bar collapse threw " + e.GetType().Name + " (logged once), full bar used: " + e.Message);
                }
            }
        }

        // First three letters of the name's first word, then the first number in the name (01 if none),
        // counted up while another box already has the same text.
        private static string Abbreviate(string name, HashSet<string> used)
        {
            string trimmed = (name ?? "").Trim();
            string firstWord = trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length > 0
                ? trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0] : "";
            StringBuilder letters = new StringBuilder();
            foreach (char c in firstWord)
            {
                if (char.IsLetter(c) && letters.Length < 3)
                {
                    letters.Append(letters.Length == 0 ? char.ToUpper(c) : char.ToLower(c));
                }
            }
            if (letters.Length == 0)
            {
                letters.Append("Grp");
            }
            int number = 1;
            Match m = Regex.Match(trimmed, "\\d+");
            long parsed;
            if (m.Success && long.TryParse(m.Value, out parsed))
            {
                number = (int)(parsed % 100);
            }
            string label = letters + number.ToString("D2");
            for (int tries = 0; used.Contains(label) && tries < 100; tries++)
            {
                number = (number + 1) % 100;
                label = letters + number.ToString("D2");
            }
            used.Add(label);
            return label;
        }

        // ---- layout -------------------------------------------------------

        // After vanilla's (or our larger group's) layout, which gave each box one ordinary slot: each box
        // is given its fixed pixel width, every later entry moves right by what was added, and the whole
        // bar is re-centred. Boxes therefore never overlap each other, the neighbouring frames or people.
        public static void LayoutPostfix(List<Vector2> outDrawLocs, float scale)
        {
            if (boxes.Count == 0)
            {
                return;
            }
            GameFont oldFont = Text.Font;
            try
            {
                ColonistBar bar = Find.ColonistBar;
                List<ColonistBar.Entry> entries = (List<ColonistBar.Entry>)entriesField.GetValue(bar);
                if (outDrawLocs.Count != entries.Count)
                {
                    boxes.Clear();
                    return;
                }
                Text.Font = GameFont.Small;
                float shift = 0f;
                for (int i = 0; i < entries.Count; i++)
                {
                    Vector2 p = outDrawLocs[i];
                    Box box;
                    if (boxes.TryGetValue(entries[i].group, out box) && box.index == i)
                    {
                        float s = InterfaceChanges.Sizing.ColonistBarSizing.Active ? InterfaceChanges.Sizing.ColonistBarSizing.ScaleForEntry(i) : scale;
                        float w = Mathf.Max(MinBoxW, Text.CalcSize(box.label).x + 12f);
                        float h = Mathf.Max(MinBoxH, ColonistBar.BaseSize.y * s);
                        shift += BoxGap;
                        box.rect = new Rect(p.x + shift, p.y, w, h);
                        outDrawLocs[i] = new Vector2(p.x + shift, p.y);
                        shift += w - ColonistBar.BaseSize.x * s + BoxGap;
                    }
                    else
                    {
                        outDrawLocs[i] = new Vector2(p.x + shift, p.y);
                    }
                }
                float half = shift / 2f;
                for (int i = 0; i < outDrawLocs.Count; i++)
                {
                    outDrawLocs[i] = new Vector2(outDrawLocs[i].x - half, outDrawLocs[i].y);
                }
                foreach (Box box in boxes.Values)
                {
                    box.rect.x -= half;
                }
            }
            catch (Exception e)
            {
                boxes.Clear();
                if (!layoutWarned)
                {
                    layoutWarned = true;
                    Logger.Warning("Colonist bar box layout threw " + e.GetType().Name + " (logged once): " + e.Message);
                }
            }
            finally
            {
                Text.Font = oldFont;
            }
        }

        // ---- drawing ------------------------------------------------------

        // Replaces vanilla's grey frame for a box group: the box is drawn on its own rect, which the click
        // handler below uses too.
        public static bool FramePrefix(int group)
        {
            Box box;
            if (boxes.Count == 0 || !boxes.TryGetValue(group, out box))
            {
                return true;
            }
            try
            {
                GameFont oldFont = Text.Font;
                TextAnchor oldAnchor = Text.Anchor;
                bool oldWrap = Text.WordWrap;
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                Text.WordWrap = false;
                Rect rect = box.rect;
                Widgets.DrawRectFast(rect, Mouse.IsOver(rect) ? new Color(0.28f, 0.32f, 0.38f, 0.95f) : new Color(0.12f, 0.14f, 0.17f, 0.9f));
                Widgets.DrawBox(rect, 1);
                Widgets.Label(rect, box.label);
                TooltipHandler.TipRegion(rect, new TipSignal(box.tip, 724000 + group));
                Text.Font = oldFont;
                Text.Anchor = oldAnchor;
                Text.WordWrap = oldWrap;
            }
            catch (Exception e)
            {
                if (!drawWarned)
                {
                    drawWarned = true;
                    Logger.Warning("Colonist bar box drawing threw " + e.GetType().Name + " (logged once): " + e.Message);
                }
            }
            return false;
        }

        // ---- clicks -------------------------------------------------------

        // Every box is clicked here, on exactly the rect it is drawn on, and vanilla's frame click is
        // skipped for it (vanilla's frames are wider than the gaps at a small scale, overlap, and the
        // last group handled won). Same conditions and actions as vanilla's HandleGroupFrameClicks:
        // a map box goes to its map, a caravan box to the caravan's first pawn.
        public static bool ClicksPrefix(int group)
        {
            Box box;
            if (boxes.Count == 0 || !boxes.TryGetValue(group, out box))
            {
                return true;
            }
            try
            {
                Rect rect = box.rect;
                Event ev = Event.current;
                if (ev.type == EventType.MouseUp && ev.button == 0 && Mouse.IsOver(rect))
                {
                    bool world = WorldRendererUtility.WorldRenderedNow;
                    if ((!world && !Find.Selector.dragBox.IsValidAndActive) || (world && !Find.WorldSelector.dragBox.IsValidAndActive))
                    {
                        Find.Selector.dragBox.active = false;
                        Find.WorldSelector.dragBox.active = false;
                        if (box.map != null)
                        {
                            // Vanilla also plays the MapSelected click sound here; the reference DLLs lack the audio module.
                            CameraJumper.TryHideWorld();
                            Current.Game.CurrentMap = box.map;
                            Logger.Info("Colonist bar: box " + box.label + " clicked, map " + box.map.uniqueID + " shown.");
                        }
                        else if (box.firstPawn != null)
                        {
                            if (world)
                            {
                                CameraJumper.TrySelect(box.firstPawn);
                            }
                            else
                            {
                                CameraJumper.TryJumpAndSelect(box.firstPawn);
                            }
                            Logger.Info("Colonist bar: box " + box.label + " clicked, jumped to that group.");
                        }
                        ev.Use();
                    }
                }
                if (ev.type == EventType.MouseDown && ev.button == 1 && Mouse.IsOver(rect))
                {
                    ev.Use();
                }
            }
            catch (Exception e)
            {
                Logger.Warning("Colonist bar box click threw " + e.GetType().Name + ": " + e.Message);
            }
            return false;
        }
    }
}
