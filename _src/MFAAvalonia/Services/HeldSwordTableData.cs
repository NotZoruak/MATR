using System;
using System.Collections.Generic;
using System.Linq;
using MFAAvalonia.Models;
using MFAAvalonia.ViewModels.Pages;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Services;

public static class HeldSwordTableData
{
    private static readonly string[] ChineseNumbers = ["零", "一", "二", "三", "四", "五", "六"];
    private static readonly Dictionary<string, string> CharmNames = new()
    {
        ["1"] = "御守", ["2"] = "御守·极", ["3155"] = "御守·桃"
    };

    private static readonly Dictionary<string, string> SwordBookNames =
        JArray.Parse(CatalogResources.Read("GameSwordBookCatalog.json")).OfType<JObject>()
            .ToDictionary(item => item["number"]!.ToString(), item => item["name"]!.ToString());

    // 刀帐中髭切、膝丸等有多个同名形态，不能按重名或编号奇偶判断极化。
    internal static string DisplayName(JObject? definition, string id, string fallback)
    {
        if (definition?["name"]?.ToString() is { Length: > 0 } name)
            return definition["symbol"]?.ToString() == "2" ? name + "·极" : name;

        if (!SwordBookNames.TryGetValue(id, out var bookName)) return fallback;
        return id is "181" or "183" or "185" or "187" or "191" or "193" or "195" or "197"
            ? bookName + "·极" : bookName;
    }

    public static List<HeldSwordRow> Build(GameOverviewSnapshot snapshot, JObject catalog)
    {
        if (!snapshot.HasFullSwordPool) return [];
        var kiwameDefinitionsByName = (catalog["swords"] as JObject)?.Properties()
            .Select(property => property.Value as JObject)
            .Where(definition => definition?["symbol"]?.ToString() == "2")
            .OfType<JObject>()
            .GroupBy(definition => definition["name"]?.ToString() ?? "")
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal)
            ?? [];
        return snapshot.HeldSwords.Select(pair =>
        {
            var raw = pair.Value;
            var definition = catalog["swords"]?[raw["sword_id"]?.ToString() ?? ""] as JObject;
            var level = long.TryParse(raw["level"]?.ToString(), out var number) ? number : 0;
            var experience = long.TryParse(raw["exp"]?.ToString(), out var exp) ? exp : 0;
            var max = definition?["max_level"]?.Value<long>() ?? 0;
            var growth = definition?["grow_type"]?.ToString();
            var next = catalog["levels"]?[growth + ":" + (level + 1)]?.Value<long>();
            var isKiwame = definition?["symbol"]?.ToString() == "2";
            var curveDefinition = isKiwame
                ? definition
                : definition?["name"]?.ToString() is { } name
                    ? kiwameDefinitionsByName.GetValueOrDefault(name)
                    : null;
            var curveType = SwordExpCurves.GetSwordTypeByGrowType(curveDefinition?["grow_type"]?.Value<long>() ?? 0)
                ?? (isKiwame
                    ? null
                    : SwordExpCurves.GetSwordTypeByPreKiwameType(
                        definition?["type"]?.Value<long>() ?? 0,
                        definition?["type_real"]?.Value<long>() ?? 0));
            long? projectedLevel = null;
            long? projectedExperience = null;
            long? projectedNeededExperience = null;
            var trainingExp = curveType == null ? 0 : SwordExpCurves.GetKiwameTrainingExp(curveType);
            if (curveType != null && (isKiwame || experience >= trainingExp))
            {
                projectedExperience = isKiwame
                    ? experience
                    : experience - trainingExp;
                projectedLevel = SwordExpCurves.GetKiwameLevelByRetainedExp(curveType, projectedExperience.Value);
                if (projectedLevel < SwordExpCurves.MaximumLevel)
                {
                    var nextLevelExperience = isKiwame
                        ? SwordExpCurves.GetKiwameCumulativeExp(curveType, (int)projectedLevel.Value + 1)
                        : SwordExpCurves.GetPreKiwameCumulativeExp(curveType, (int)projectedLevel.Value + 1);
                    projectedNeededExperience = Math.Max(0, nextLevelExperience - experience);
                }
            }
            string? EquippedId(string key)
            {
                var id = raw[key]?.ToString();
                return long.TryParse(id, out var value) && value > 0 ? id : null;
            }

            string? EquipmentKind(string id) => snapshot.EquipmentKinds.GetValueOrDefault("equip:" + id);
            string? EquipmentName(string? kind) => kind == null ? null : catalog["equipment"]?["equip_master"]?[kind]?.ToString();

            HeldSwordRow.Troop? ReadTroop(int slot)
            {
                var id = EquippedId("equip_serial_id" + slot);
                if (id == null) return null;
                var kind = EquipmentKind(id);
                var name = EquipmentName(kind)?.Split('·')[0] ?? "未知刀装";
                var current = snapshot.EquipmentKinds.GetValueOrDefault("soldier:" + id) ?? "—";
                var maximum = kind == null ? null : catalog["equipment"]?["equip_soldier"]?[kind]?.ToString();
                return new HeldSwordRow.Troop(name, current, maximum ?? "—");
            }

            var horseId = EquippedId("horse_serial_id");
            var charmId = EquippedId("item_id");
            var treasureId = EquippedId("artifact_serial_id1");
            var treasureKind = treasureId == null ? null : snapshot.EquipmentKinds.GetValueOrDefault("artifact:" + treasureId);
            var treasureName = treasureKind == null ? null : catalog["equipment"]?["artifact_master"]?[treasureKind]?.ToString();
            long? EquipmentMobility(string? serial)
            {
                if (serial == null) return 0;
                var kind = EquipmentKind(serial);
                return long.TryParse(kind == null ? null : catalog["equipment"]?["equip_mobile"]?[kind]?.ToString(), out var value) ? value : null;
            }
            long? baseMobility = long.TryParse(raw["mobile"]?.ToString(), out var baseMobile) ? baseMobile : null;
            long? troopMobility = 0;
            for (var slot = 1; slot <= 3; slot++) troopMobility += EquipmentMobility(EquippedId("equip_serial_id" + slot));
            var horseMobility = EquipmentMobility(horseId);
            // 宝物响应已包含强化后的属性，不能再次叠加强化表。
            long? treasureMobility = treasureId == null ? 0 : long.TryParse(snapshot.EquipmentKinds.GetValueOrDefault("mobile:artifact:" + treasureId), out var artifactMobile) ? artifactMobile : null;
            var equippedMobility = baseMobility + troopMobility + horseMobility + treasureMobility;
            var swordId = raw["sword_id"]?.ToString() ?? "";
            var nameText = DisplayName(definition, swordId, "刀剑 ID：" + swordId);
            return new HeldSwordRow
            {
                Serial = pair.Key, Data = raw, Definition = definition, Name = nameText,
                Team = FormatTeamPosition(snapshot, pair.Key),
                TeamFilter = FormatTeamFilter(snapshot, pair.Key),
                Troops = [ReadTroop(1), ReadTroop(2), ReadTroop(3)],
                Horse = horseId == null ? "—" : EquipmentName(EquipmentKind(horseId)) ?? "马匹 #" + horseId,
                Charm = charmId == null ? "—" : CharmNames.GetValueOrDefault(charmId) ?? "御守 #" + charmId,
                Treasure = treasureId == null ? "—" : treasureName ?? "未知宝物",
                EquippedMobility = equippedMobility,
                MobilityTip = $"本体：{HeldSwordRow.Text(baseMobility)}\n刀装：{HeldSwordRow.Text(troopMobility)}\n马匹：{HeldSwordRow.Text(horseMobility)}\n宝物：{HeldSwordRow.Text(treasureMobility)}\n装备后机动：{HeldSwordRow.Text(equippedMobility)}",
                IsKiwame = isKiwame,
                ProjectedKiwameLevel = projectedLevel,
                ProjectedExperience = projectedExperience,
                NeededExperience = projectedLevel.HasValue
                    ? projectedNeededExperience
                    : max > 0 && level >= max ? 0 : next.HasValue ? Math.Max(0, next.Value - experience) : null
            };
        }).ToList();
    }

    private static string FormatTeamPosition(GameOverviewSnapshot snapshot, string serial)
    {
        if (!snapshot.SwordTeams.TryGetValue(serial, out var team)) return "未编队";
        if (!snapshot.SwordTeamPositions.TryGetValue(serial, out var position)
            || !int.TryParse(team, out var teamNumber)
            || !int.TryParse(position, out var slotNumber)
            || teamNumber < 1 || teamNumber >= ChineseNumbers.Length
            || slotNumber < 1 || slotNumber >= ChineseNumbers.Length)
            return "部队 " + team;
        return ChineseNumbers[slotNumber] + "之" + ChineseNumbers[teamNumber];
    }

    private static string FormatTeamFilter(GameOverviewSnapshot snapshot, string serial)
    {
        if (!snapshot.SwordTeams.TryGetValue(serial, out var team)) return "未编队";
        return int.TryParse(team, out var teamNumber) && teamNumber > 0 && teamNumber < ChineseNumbers.Length
            ? "部队" + ChineseNumbers[teamNumber]
            : "部队 " + team;
    }

    public static JObject LoadCatalog()
    {
        return JObject.Parse(CatalogResources.Read("GameSwordCatalog.json"));
    }
}
