using System.Runtime.CompilerServices;
using InterfaceChanges.Bills;
using InterfaceChanges.Utility;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Naming
{
    // Names for benches and their bills (ii-architecture.md section 57). They
    // are kept in the bench's CompBillTools, so they save with the bench.
    public static class Names
    {
        private static CompBillTools CompOf(Thing bench)
        {
            return (bench as ThingWithComps)?.GetComp<CompBillTools>();
        }

        // Surgery bills are not named (226.12-A): only production bills.
        private static CompBillTools CompOf(Bill bill)
        {
            return bill is Bill_Production ? CompOf(bill.billStack?.billGiver as Thing) : null;
        }

        // Names of copies that are on no bench yet (226.13). Held weakly: a
        // copy that is never pasted takes its entry with it, and none is saved.
        private static readonly ConditionalWeakTable<Bill, string> copied = new ConditionalWeakTable<Bill, string>();

        public static string Of(Bill bill)
        {
            Commit(bill);
            CompBillTools comp = CompOf(bill);
            if (comp != null) return comp.BillName(bill) ?? "";
            return copied.TryGetValue(bill, out string name) ? name : "";
        }

        // From the Bill.Clone postfix. The copy gets its own id after this, so
        // the name rides on the object until the copy is on a bench.
        public static void Copied(Bill source, Bill copy)
        {
            string name = Of(source);
            if (name.Length == 0 || copy == null) return;
            copied.Remove(copy);
            copied.Add(copy, name);
            Logger.Info("BILLNAME copy of '" + name + "' taken from " + source.GetUniqueLoadID());
        }

        // Stores a copy's name once it is on a bench.
        public static void Commit(Bill bill)
        {
            if (!copied.TryGetValue(bill, out string name)) return;
            CompBillTools comp = CompOf(bill);
            if (comp == null) return;
            copied.Remove(bill);
            comp.SetBillName(bill, name);
            Logger.Info("BILLNAME pasted '" + name + "' as " + bill.GetUniqueLoadID() + " on " + Where(comp.parent));
        }

        public static bool CanName(Bill bill)
        {
            return CompOf(bill) != null;
        }

        public static void Set(Bill bill, string name)
        {
            Commit(bill); // or a pasted name would later overwrite this one
            CompBillTools comp = CompOf(bill);
            if (comp == null) return;
            string old = comp.BillName(bill) ?? "";
            name = Tidy(name);
            if (name == old) return;
            comp.SetBillName(bill, name);
            Logger.Info("BILLNAME " + Change(old, name) + " " + bill.GetUniqueLoadID() + " on " + Where(comp.parent));
        }

        public static void Set(CompBillTools comp, string name)
        {
            string old = comp.benchName ?? "";
            name = Tidy(name);
            if (name == old) return;
            string before = Where(comp.parent);
            comp.benchName = name.Length == 0 ? null : name;
            Logger.Info("BENCHNAME " + Change(old, name) + " " + before);
        }

        public static string Tidy(string name)
        {
            return XmlText.Clean(name).Trim();
        }

        private static string Change(string old, string name)
        {
            if (name.Length == 0) return "cleared '" + old + "' from";
            return old.Length == 0 ? "set '" + name + "' on" : "renamed '" + old + "' to '" + name + "' on";
        }

        private static string Where(Thing bench)
        {
            Map map = bench.MapHeld;
            string place = map == null ? "no map" : map.Parent == null ? "map " + map.Index : map.Parent.LabelCap.ToString();
            return bench.LabelShort + " (" + bench.def.defName + ") on " + place;
        }
    }

    public class BenchNameTarget : IRenameable
    {
        private readonly CompBillTools comp;

        public BenchNameTarget(CompBillTools comp) { this.comp = comp; }

        public string RenamableLabel
        {
            get { return comp.benchName ?? ""; }
            set { Names.Set(comp, value); }
        }

        public string BaseLabel => comp.parent.def.label;
        public string InspectLabel => RenamableLabel;
    }

    public class BillNameTarget : IRenameable
    {
        private readonly Bill bill;

        public BillNameTarget(Bill bill) { this.bill = bill; }

        public string RenamableLabel
        {
            get { return Names.Of(bill); }
            set { Names.Set(bill, value); }
        }

        public string BaseLabel => bill.Label;
        public string InspectLabel => RenamableLabel;
    }

    public class Dialog_RenameNamed : Dialog_Rename<IRenameable>
    {
        public Dialog_RenameNamed(IRenameable target) : base(target) { }

        // 226.6-A: an empty box brings back the game's label. Duplicates are allowed (226.5-A).
        protected override AcceptanceReport NameIsValid(string name)
        {
            return true;
        }
    }
}
