using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AssetsManager.Views.Models.Monitor
{
    internal sealed record HextechDropBranch(
        string Label, decimal? DropRate, string Query, HextechDropBranch[] Children, int Quantity = 0, string LootId = null)
    {
        public string OddsText => DropRate?.ToString("0.####%", CultureInfo.InvariantCulture);

        public string DisplayName => (LootId ?? string.Empty).ToUpperInvariant() switch
        {
            "LOOTTABLE_CHEST_CHAMPION_MASTERY_1" => "Main reward pool",
            "LOOTTABLE_CHEST_CHAMPION_MASTERY_2" or "LOOTBUNDLE_MYTHIC_10" => "Mythic Essence",
            "LOOTBUNDLE_CHEST_GENERIC" => "Hextech Chest + Key",
            "LOOTTABLE_CHEST_GENERIC_1" => "Skin shards & Ultimate skins",
            "LOOTTABLE_CHEST_GENERIC_2" => "Champion shards",
            "LOOTTABLE_CHEST_GENERIC_3" or "LOOTBUNDLE_WARD_COSMETIC_1" => "Ward skin shard + Orange Essence",
            "LOOTTABLE_CHEST_GENERIC_4" => "Permanent Mythic skin",
            "LOOTTABLE_CHEST_GENERIC_5" => "Emotes",
            "LOOTBUNDLE_ICON_COSMETIC_1" => "Summoner icon + Orange Essence",
            _ => GetOutcomeName()
        };

        private string GetOutcomeName()
        {
            if (string.IsNullOrEmpty(Query)) return "Reward group";
            if (Query.Contains("CURRENCY_mythic", StringComparison.OrdinalIgnoreCase)) return "Mythic Essence";
            if (Query.Contains("CURRENCY_cosmetic", StringComparison.OrdinalIgnoreCase)) return "Orange Essence";
            if (Query.Contains("MATERIAL_key", StringComparison.OrdinalIgnoreCase)) return "Hextech Key";
            if (Query.Contains("CHEST_generic", StringComparison.OrdinalIgnoreCase)) return "Hextech Chest";
            if (Query.Contains("SKIN_RENTAL", StringComparison.OrdinalIgnoreCase))
                return Query.Contains("WARDSKIN", StringComparison.OrdinalIgnoreCase) ? "Eligible ward skins" : "Eligible skins";
            if (Query.Contains("CHAMPION_RENTAL", StringComparison.OrdinalIgnoreCase)) return "Eligible champion shards";
            if (Query.Contains("SUMMONERICON", StringComparison.OrdinalIgnoreCase)) return "Eligible summoner icons";
            if (Query.Contains("EMOTE", StringComparison.OrdinalIgnoreCase)) return "Eligible emotes";
            if (Query.Contains("hasTag(\"exclusive\")", StringComparison.OrdinalIgnoreCase)) return "Eligible Mythic skins";
            return "Eligible rewards";
        }

        public IEnumerable<HextechDropBranch> RewardLeaves() => Children is { Length: > 0 }
            ? Children.SelectMany(child => child.RewardLeaves())
            : string.IsNullOrWhiteSpace(Query) ? Array.Empty<HextechDropBranch>() : new[] { this };
    }

    internal sealed record HextechReward(
        string LootName, string Name, string Kind, string Rarity, string ArtworkPath, string LocalizedName)
    {
        // Some loot catalogs omit the key, including in previously saved snapshots.
        public string ArtworkPath { get; init; } = string.IsNullOrWhiteSpace(ArtworkPath) &&
            string.Equals(LootName, "MATERIAL_key", StringComparison.OrdinalIgnoreCase)
            ? "plugins/rcp-be-lol-game-data/global/default/assets/loot/hextechkey_490x490reward.png"
            : ArtworkPath;
    }

    internal sealed record HextechChestModel(
        string ClientTarget,
        string InstallDirectory,
        HextechDropBranch[] Groups,
        IReadOnlyDictionary<string, HextechReward[]> RewardsByQuery,
        int UnavailableQueries,
        bool HasPityRules,
        DateTimeOffset FetchedAt = default)
    {
        public HextechReward[] GetRewards(HextechDropBranch branch) =>
            (branch?.RewardLeaves().Select(leaf => leaf.Query) ?? RewardsByQuery.Keys)
            .Distinct(StringComparer.Ordinal)
            .Where(RewardsByQuery.ContainsKey)
            .SelectMany(query => RewardsByQuery[query])
            .DistinctBy(reward => reward.LootName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(reward => reward.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }
}
