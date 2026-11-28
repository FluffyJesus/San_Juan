using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SanJuanShip
{
    /// Shipyard on the San Juan: the arrows skip options that cannot go with the rest of the ORDER (an option's 'requires'
    /// must be ordered, its 'requiresDisabled' must not), and after a change every other part whose ordered option became
    /// impossible falls back to its first possible option (usually '(No ...)'). Vanilla only paints such orders red.
    [HarmonyPatch(typeof(ShipyardPartsInstaller), "ChangeOrderedOption")]
    internal static class ShipyardFilter
    {
        static bool Prefix(ShipyardPartsInstaller __instance, int partIndex, int change)
        {
            var tr = Traverse.Create(__instance);
            var parts = tr.Field("currentParts").GetValue<BoatCustomParts>();
            var order = tr.Field("currentOrder").GetValue<BoatPartsOrder>();
            if (parts == null || order == null || ShipLoader.Boat == null || parts.gameObject != ShipLoader.Boat) return true;   // not ours: vanilla
            var ap = parts.availableParts; var oo = order.orderedOptions;
            int n = ap[partIndex].partOptions.Count, cur = oo[partIndex], step = change >= 0 ? 1 : -1;
            for (int k = 1; k <= n; k++)
            {
                int cand = ((cur + step * k) % n + n) % n;
                oo[partIndex] = cand;
                if (Possible(ap, oo, partIndex)) break;
                if (k == n) oo[partIndex] = cur;
            }
            Text(partIndex, ap[partIndex].partOptions[oo[partIndex]].optionName);
            // dependants of the changed part
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < ap.Count; i++)
                {
                    if (i == partIndex || Possible(ap, oo, i)) continue;
                    int keep = oo[i];
                    for (int c = 0; c < ap[i].partOptions.Count; c++) { oo[i] = c; if (Possible(ap, oo, i)) break; }
                    if (!Possible(ap, oo, i)) oo[i] = keep;
                    Text(i, ap[i].partOptions[oo[i]].optionName);
                }
            var yard = tr.Field("shipyard").GetValue<Shipyard>();
            if (yard) { yard.sailInstaller.RecheckAllSailsCols(); yard.UpdateOrder(); }
            return false;
        }

/// only parts shown on the open category page have a text row (ChangePartsOptionText would write into row 0 otherwise)
        static void Text(int part, string text)
        {
            var btns = Traverse.Create(ShipyardUI.instance).Field("partOptionsLeftButtons").GetValue() as System.Array;
            if (btns == null) return;
            foreach (var b in btns)
            {
                var c = b as Component; if (!c || !c.gameObject.activeSelf) continue;
                if (Traverse.Create(b).Field("index").GetValue<int>() == part) { ShipyardUI.instance.ChangePartsOptionText(part, text); return; }
            }
        }

        static bool Possible(List<BoatPart> ap, int[] oo, int part)
        {
            var o = ap[part].partOptions[oo[part]];
            if (o.requires != null) foreach (var r in o.requires) if (r && !Ordered(ap, oo, r)) return false;
            if (o.requiresDisabled != null) foreach (var r in o.requiresDisabled) if (r && Ordered(ap, oo, r)) return false;
            return true;
        }

        static bool Ordered(List<BoatPart> ap, int[] oo, BoatPartOption opt)
        {
            for (int i = 0; i < ap.Count; i++)
            {
                int idx = ap[i].partOptions.IndexOf(opt);
                if (idx >= 0) return oo[i] == idx;
            }
            return opt.gameObject.activeInHierarchy;   // not an option of any part: as the game sees it
        }
    }
}
