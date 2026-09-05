using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeepkistNetworking;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class FastCosmeticLoader
{
    private static readonly string[] DisplayIndexFields =
    {
        "display_zeepkists_index",
        "display_hats_index",
        "display_colors_index",
        "display_glasses_index",
        "display_wheel_index",
        "display_paraglider_index",
        "display_horn_index",
    };

    public static async Task InitializeAsync(CancellationToken token)
    {
        CosmeticWardrobe wardrobe = CosmeticWardrobe.Instance;
        Family[] families = BuildFamilies(wardrobe);
        int workTotal = CountWork(families);
        int workDone = 0;
        var slice = Stopwatch.StartNew();
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.Cosmetics,
            450,
            1000,
            "Building cosmetic dictionaries");

        for (int index = wardrobe.transform.childCount - 1; index >= 0; index--)
            UnityEngine.Object.Destroy(wardrobe.transform.GetChild(index).gameObject);

        foreach (Family family in families)
        {
            token.ThrowIfCancellationRequested();
            foreach (CosmeticShelf shelf in family.DlcShelves)
            {
                if (!family.LoadingShelves.Contains(shelf))
                    family.LoadingShelves.Add(shelf);
                workDone++;
                await YieldIfNeeded(slice, workDone, workTotal, token);
            }

            family.All.Clear();
            foreach (CosmeticShelf shelf in family.LoadingShelves)
            {
                foreach (CosmeticItemBase item in shelf.cosmetics)
                {
                    int id = item.GetCompleteID();
                    if (!family.All.ContainsKey(id))
                        family.All.Add(id, item);
                    workDone++;
                    await YieldIfNeeded(slice, workDone, workTotal, token);
                }
            }

            family.DisplayShelves.Clear();
            family.DisplayIndices.Clear();
            foreach (CosmeticShelf shelf in family.LoadingShelves)
            {
                if (!shelf.dontCreateDisplayShelf)
                {
                    var holder = new GameObject(family.Type + ": " + shelf.GetFamilyID());
                    holder.transform.SetParent(wardrobe.transform, false);
                    CosmeticShelf display = holder.AddComponent<CosmeticShelf>();
                    display.SetupAsDisplayShelf(shelf.GetFamilyID(), shelf.cosmeticType, shelf.localizedShelfName);
                    family.DisplayShelves.Add(display);
                    family.DisplayIndices.Add(display.GetFamilyID(), family.DisplayShelves.Count - 1);
                }
                workDone++;
                await YieldIfNeeded(slice, workDone, workTotal, token);
            }

            foreach (CosmeticItemBase item in family.All.Values)
            {
                int shelfId = item.alternativeOptionalDisplayShelf
                    ? item.alternativeOptionalDisplayShelf.GetFamilyID()
                    : item.parentShelf.GetFamilyID();
                if (family.DisplayIndices.TryGetValue(shelfId, out int displayIndex))
                    family.DisplayShelves[displayIndex].cosmetics.Add(item);
                workDone++;
                await YieldIfNeeded(slice, workDone, workTotal, token);
            }
        }

        if (PlayerManager.Instance.unlock_everything && Application.isEditor)
        {
            foreach (Family family in families)
            {
                foreach (CosmeticShelf shelf in family.LoadingShelves)
                {
                    foreach (CosmeticItemBase item in shelf.cosmetics)
                    {
                        wardrobe.UnlockNewCosmeticStep1(item);
                        await YieldIfNeeded(slice, workDone, workTotal, token);
                    }
                }
            }
            wardrobe.UnlockNewCosmeticStep2();
        }
        else
        {
            foreach (Family family in families)
            {
                family.Unlocked.Clear();
                family.UnlockedList.Clear();
                List<int> unlockedIds = ProgressionManager.Instance.GetUnlockedCosmeticIDs(family.Type);
                foreach (int id in unlockedIds)
                {
                    if (family.All.TryGetValue(id, out CosmeticItemBase item) &&
                        !family.Unlocked.ContainsKey(id) && item.parentShelf.AllowUnlocked())
                    {
                        family.Unlocked.Add(id, item);
                    }
                    await YieldIfNeeded(slice, workDone, workTotal, token);
                }
                foreach (CosmeticShelf shelf in family.DlcShelves)
                {
                    if (!shelf.AllowUnlocked())
                        continue;
                    foreach (CosmeticItemBase item in shelf.cosmetics)
                    {
                        int id = item.GetCompleteID();
                        if (!family.Unlocked.ContainsKey(id))
                            family.Unlocked.Add(id, item);
                        await YieldIfNeeded(slice, workDone, workTotal, token);
                    }
                }
                family.UnlockedList.AddRange(family.Unlocked.Values);
                family.UnlockedList.Sort(new CosmeticItemBaseComparer());
            }
        }

        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Cosmetics,
            850,
            1000,
            "Cosmetics ready");
    }

    public static void RestoreForVanilla()
    {
        CosmeticWardrobe wardrobe = CosmeticWardrobe.Instance;
        if (wardrobe == null)
            return;
        for (int index = wardrobe.transform.childCount - 1; index >= 0; index--)
            UnityEngine.Object.Destroy(wardrobe.transform.GetChild(index).gameObject);
        foreach (Family family in BuildFamilies(wardrobe))
        {
            foreach (CosmeticShelf dlc in family.DlcShelves)
            {
                while (family.LoadingShelves.Remove(dlc))
                {
                }
            }
            family.All.Clear();
            family.Unlocked.Clear();
            family.UnlockedList.Clear();
            family.DisplayShelves.Clear();
            family.DisplayIndices.Clear();
        }
    }

    private static async Task YieldIfNeeded(
        Stopwatch slice,
        int current,
        int total,
        CancellationToken token)
    {
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Cosmetics,
            FastLoadProgressTracker.ScaleSegment(450, 850, current, total),
            1000,
            FastLoadProgressTracker.FormatCount("Cosmetics", current, total));
        if (!FastGameLoadRuntime.SliceExpired)
            return;
        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        await FastGameLoadRuntime.NextFrame();
        token.ThrowIfCancellationRequested();
        slice.Restart();
    }

    private static int CountWork(IEnumerable<Family> families)
    {
        // Include DLC shelves before they are appended to LoadingShelves. The final unit
        // covers unlock application, which must finish before the row is retired.
        int count = 1;
        foreach (Family family in families)
        {
            var shelves = new List<CosmeticShelf>(family.LoadingShelves);
            foreach (CosmeticShelf shelf in family.DlcShelves)
                if (!shelves.Contains(shelf)) shelves.Add(shelf);
            count += family.DlcShelves.Count + shelves.Count;
            var uniqueIds = new HashSet<int>();
            foreach (CosmeticShelf shelf in shelves)
            {
                count += shelf.cosmetics.Count;
                foreach (CosmeticItemBase item in shelf.cosmetics)
                    uniqueIds.Add(item.GetCompleteID());
            }
            count += uniqueIds.Count;
        }
        return count;
    }

    private static Family[] BuildFamilies(CosmeticWardrobe wardrobe)
    {
        var all = new[]
        {
            wardrobe.everyZeepkist, wardrobe.everyHat, wardrobe.everyColor, wardrobe.everyGlasses,
            wardrobe.everyWheel, wardrobe.everyParaglider, wardrobe.everyHorn,
        };
        var unlocked = new[]
        {
            wardrobe.unlockedZeepkist, wardrobe.unlockedHat, wardrobe.unlockedColor, wardrobe.unlockedGlasses,
            wardrobe.unlockedWheel, wardrobe.unlockedParaglider, wardrobe.unlockedHorn,
        };
        var loading = new[]
        {
            wardrobe.zeepkistShelfs, wardrobe.hatShelfs, wardrobe.colorShelfs, wardrobe.glassesShelfs,
            wardrobe.wheelShelfs, wardrobe.paragliderShelfs, wardrobe.hornShelfs,
        };
        var dlc = new[]
        {
            wardrobe.zeepkistDLC, wardrobe.hatDLC, wardrobe.colorDLC, wardrobe.glassesDLC,
            wardrobe.wheelDLC, wardrobe.paragliderDLC, wardrobe.hornDLC,
        };
        var display = new[]
        {
            wardrobe.display_zeepkists, wardrobe.display_hats, wardrobe.display_colors, wardrobe.display_glasses,
            wardrobe.display_wheel, wardrobe.display_paraglider, wardrobe.display_horn,
        };
        var unlockedLists = new[]
        {
            wardrobe.zeepkistList, wardrobe.hatList, wardrobe.colorList, wardrobe.glassesList,
            wardrobe.wheelList, wardrobe.paragliderList, wardrobe.hornList,
        };
        var result = new Family[7];
        for (int index = 0; index < result.Length; index++)
        {
            FieldInfo field = typeof(CosmeticWardrobe).GetField(
                                  DisplayIndexFields[index],
                                  BindingFlags.Instance | BindingFlags.NonPublic)
                              ?? throw new MissingFieldException(typeof(CosmeticWardrobe).FullName, DisplayIndexFields[index]);
            result[index] = new Family(
                (CosmeticItemType)index,
                all[index],
                unlocked[index],
                loading[index],
                dlc[index],
                display[index],
                unlockedLists[index],
                (Dictionary<int, int>)field.GetValue(wardrobe));
        }
        return result;
    }

    private sealed class Family
    {
        public Family(
            CosmeticItemType type,
            Dictionary<int, CosmeticItemBase> all,
            Dictionary<int, CosmeticItemBase> unlocked,
            List<CosmeticShelf> loadingShelves,
            List<CosmeticShelf> dlcShelves,
            List<CosmeticShelf> displayShelves,
            List<CosmeticItemBase> unlockedList,
            Dictionary<int, int> displayIndices)
        {
            Type = type;
            All = all;
            Unlocked = unlocked;
            LoadingShelves = loadingShelves;
            DlcShelves = dlcShelves;
            DisplayShelves = displayShelves;
            UnlockedList = unlockedList;
            DisplayIndices = displayIndices;
        }

        public CosmeticItemType Type { get; }
        public Dictionary<int, CosmeticItemBase> All { get; }
        public Dictionary<int, CosmeticItemBase> Unlocked { get; }
        public List<CosmeticShelf> LoadingShelves { get; }
        public List<CosmeticShelf> DlcShelves { get; }
        public List<CosmeticShelf> DisplayShelves { get; }
        public List<CosmeticItemBase> UnlockedList { get; }
        public Dictionary<int, int> DisplayIndices { get; }
    }
}
