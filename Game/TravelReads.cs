using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using MapParty14.Core;

namespace MapParty14.Game;

/// <summary>
/// Read-only inputs for the route (N4): the game's teleport list, your free destination, teleport discounts on your
/// status effects, and the two fee sheets. The same reads Aetherpath (KosHome) makes. Framework thread only.
/// </summary>
public static class TravelReads
{
    /// <summary>TerritoryTypeTelepo + TelepoRelay; an empty map when the sheets can't be read (fares then come from the live list only).</summary>
    public static FeeMap LoadFeeMap(IDataManager data, IPluginLog log)
    {
        var points = new Dictionary<uint, TelepoPoint>();
        var relays = new Dictionary<byte, TelepoRelayRow>();
        try
        {
            foreach (var row in data.GetExcelSheet<TerritoryTypeTelepo>())
                points[row.RowId] = new TelepoPoint(row.X, row.Y, row.Expansion, (byte)row.Relay.RowId);
            foreach (var row in data.GetExcelSheet<TelepoRelay>())
                relays[(byte)row.RowId] = new TelepoRelayRow
                {
                    Wrap = row.Unknown_70,
                    Hops = row.Relays.Select(h => new TelepoHop(h.EnterTerritory.RowId, h.ExitTerritory.RowId, h.Cost)).ToList(),
                };
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not read the teleport fee sheets; fares come from the live teleport list only.");
            points.Clear();
            relays.Clear();
        }

        return new FeeMap(points, relays);
    }

    /// <summary>
    /// The live teleport list (attuned aetherytes, housing left out) with the fee formula checked against it.
    /// Touching IAetheryteList makes the game rebuild its list for the zone you are in.
    /// </summary>
    public static TeleportPrices Read(IAetheryteList list, IPlayerState player, IObjectTable objects, uint here, FeeMap map)
    {
        uint? free = player.IsLoaded && player.FreeAetheryte.RowId != 0 ? player.FreeAetheryte.RowId : null;
        var live = new Dictionary<uint, LiveFare>();
        foreach (var e in list)
        {
            if (e.SubIndex != 0 || e.Ward != 0 || e.Plot != 0 || e.IsSharedHouse || e.IsApartment || e.AetheryteId == 0)
                continue;
            live.TryAdd(e.AetheryteId, new LiveFare(e.AetheryteId, e.TerritoryId, e.GilCost, e.IsFavourite, free == e.AetheryteId));
        }

        int? statusMultiplier = Discounts(objects) is { } d ? TeleportFee.MultiplierFor(TeleportFee.DiscountPercent(d)) : null;
        return new TeleportPrices
        {
            Here = here,
            Live = live,
            Map = map,
            Check = FeeCheck.Check(here, live.Values.ToList(), map, statusMultiplier),
        };
    }

    /// <summary>Statuses that discount teleports (Status ParamEffect 15); null when no character is loaded.</summary>
    private static List<FeeDiscount>? Discounts(IObjectTable objects)
    {
        if (objects.LocalPlayer is not { } me)
            return null;
        var found = new List<FeeDiscount>();
        foreach (var s in me.StatusList)
        {
            if (s is null || s.StatusId == 0 || s.GameData.ValueNullable is not { } row || row.ParamEffect != TeleportFee.DiscountParamEffect)
                continue;
            // The client reads Param as a signed 16-bit number (Aetherpath's LiveState.FeeDiscounts).
            found.Add(new FeeDiscount(s.StatusId, row.Name.ToString(), (short)s.Param, row.IsFcBuff));
        }

        return found;
    }
}
