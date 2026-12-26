// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Setting;
using System.Runtime.CompilerServices;
using Windows.Storage;

namespace Snap.Hutao.Remastered.ViewModel.Guide;

public static class StaticResource
{
    private const string ContractMap = "StaticResourceContractMap";

    private static readonly Lock SyncRoot = new();

    private static readonly ApplicationDataCompositeValue DefaultResourceVersionMap = new()
    {
        // DO NOT MODIFY THIS MAP EXCEPT WHEN ADDING ENTRY
        { "AchievementIcon", 0 },
        { "AvatarCard", 0 },
        { "AvatarIcon", 0 },
        { "AvatarIconCircle", 0 },
        { "Bg", 0 },
        { "ChapterIcon", 0 },
        { "Costume", 0 },
        { "EmotionIcon", 0 },
        { "EquipIcon", 0 },
        { "GachaAvatarIcon", 0 },
        { "GachaAvatarImg", 0 },
        { "GachaEquipIcon", 0 },
        { "IconElement", 0 },
        { "ItemIcon", 0 },
        { "Mark", 0 },
        { "MonsterIcon", 0 },
        { "MonsterSmallIcon", 0 },
        { "NameCardIcon", 0 },
        { "NameCardPic", 0 },
        { "NameCardPicAlpha", 0 },
        { "Property", 0 },
        { "RelicIcon", 0 },
        { "Skill", 0 },
        { "Talent", 0 },
    };

    private static readonly ApplicationDataCompositeValue LatestResourceVersionMap = new()
    {
        { "AchievementIcon", 2 },
        { "AvatarCard", 2 },
        { "AvatarIcon", 5 },
        { "AvatarIconCircle", 1 },
        { "Bg", 3 },
        { "ChapterIcon", 3 },
        { "Costume", 2 },
        { "EmotionIcon", 3 },
        { "EquipIcon", 5 },
        { "GachaAvatarIcon", 5 },
        { "GachaAvatarImg", 4 },
        { "GachaEquipIcon", 4 },
        { "IconElement", 3 },
        { "ItemIcon", 4 },
        { "Mark", 0 },
        { "MonsterIcon", 3 },
        { "MonsterSmallIcon", 2 },
        { "NameCardIcon", 3 },
        { "NameCardPic", 4 },
        { "NameCardPicAlpha", 0 },
        { "Property", 2 },
        { "RelicIcon", 4 },
        { "Skill", 4 },
        { "Talent", 4 },
    };

    public static void Fulfill(string contractKey)
    {
        lock (SyncRoot)
        {
            ApplicationDataCompositeValue map = LocalSetting.Get(ContractMap, DefaultResourceVersionMap);
            map[contractKey] = LatestResourceVersionMap[contractKey];
            LocalSetting.Set(ContractMap, map);
        }
    }

    public static void FulfillAll()
    {
        LocalSetting.Set(ContractMap, LatestResourceVersionMap);
    }

    public static void FailAll()
    {
        LocalSetting.Set(ContractMap, DefaultResourceVersionMap);
    }

    public static bool IsAnyUnfulfilledCategoryPresent()
    {
        ApplicationDataCompositeValue map = LocalSetting.Get(ContractMap, DefaultResourceVersionMap);
        if (map.Count < LatestResourceVersionMap.Count)
        {
            return true;
        }

        foreach ((string key, object value) in map)
        {
            if (value is not int currentVersion)
            {
                return true;
            }

            if (LatestResourceVersionMap[key] is not int latestVersion)
            {
                return true;
            }

            if (currentVersion < latestVersion)
            {
                return true;
            }
        }

        return false;
    }

    public static HashSet<string> GetBundledCategorySet(IEnumerable<string> resourcePaths)
    {
        HashSet<string> result = [];
        foreach (string resourcePath in resourcePaths)
        {
            int separatorIndex = resourcePath.IndexOf('/');
            if (separatorIndex <= 0)
            {
                continue;
            }

            string category = resourcePath[..separatorIndex];
            if (LatestResourceVersionMap.ContainsKey(category))
            {
                result.Add(category);
            }
        }

        return result;
    }

    public static void FulfillBundled(IEnumerable<string> resourcePaths)
    {
        HashSet<string> bundled = GetBundledCategorySet(resourcePaths);
        if (bundled.Count == 0)
        {
            return;
        }

        lock (SyncRoot)
        {
            ApplicationDataCompositeValue map = LocalSetting.Get(ContractMap, DefaultResourceVersionMap);
            bool changed = false;
            foreach (string category in bundled)
            {
                int latestVersion = Unsafe.Unbox<int>(LatestResourceVersionMap[category]);
                if (!map.TryGetValue(category, out object? current) || current is not int currentVersion || currentVersion < latestVersion)
                {
                    map[category] = latestVersion;
                    changed = true;
                }
            }

            if (changed)
            {
                LocalSetting.Set(ContractMap, map);
            }
        }
    }

    public static HashSet<string> GetMissingCategorySet(IEnumerable<string> bundledResourcePaths)
    {
        HashSet<string> bundled = GetBundledCategorySet(bundledResourcePaths);
        HashSet<string> unfulfilled = GetUnfulfilledCategorySet();
        unfulfilled.ExceptWith(bundled);
        return unfulfilled;
    }

    public static (int DownloadableTotal, int BundledCount, int DownloadedCount, int MissingCount) GetStatusCounts(IEnumerable<string> bundledResourcePaths)
    {
        HashSet<string> bundled = GetBundledCategorySet(bundledResourcePaths);
        ApplicationDataCompositeValue map = LocalSetting.Get(ContractMap, DefaultResourceVersionMap);

        int total = 0;
        int bundledCount = 0;
        int downloadedCount = 0;
        int missingCount = 0;

        foreach ((string key, object value) in LatestResourceVersionMap)
        {
            int latestVersion = Unsafe.Unbox<int>(value);
            if (latestVersion <= 0)
            {
                continue;
            }

            total++;
            if (bundled.Contains(key))
            {
                bundledCount++;
                continue;
            }

            if (map.TryGetValue(key, out object? current) && current is int currentVersion && currentVersion >= latestVersion)
            {
                downloadedCount++;
            }
            else
            {
                missingCount++;
            }
        }

        return (total, bundledCount, downloadedCount, missingCount);
    }

    public static HashSet<string> GetUnfulfilledCategorySet()
    {
        HashSet<string> result = [];
        ApplicationDataCompositeValue map = LocalSetting.Get(ContractMap, DefaultResourceVersionMap);
        foreach ((string key, object value) in LatestResourceVersionMap)
        {
            if (!map.TryGetValue(key, out object current) || Unsafe.Unbox<int>(value) > Unsafe.Unbox<int>(current))
            {
                result.Add(key);
            }
        }

        return result;
    }
}