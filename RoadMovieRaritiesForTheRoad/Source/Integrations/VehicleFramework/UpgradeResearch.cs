using System;
using System.Linq;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

// VF checks research when ordering an upgrade, but its rejection message only
// mentions a missing prerequisite. Use the same resolved projects in the card.
[StaticConstructorOnStartup]
internal static class UpgradeResearch
{
    static UpgradeResearch()
    {
        foreach (var tree in DefDatabase<UpgradeTreeDef>.AllDefsListForReading)
        {
            if (!string.Equals(tree.modContentPack?.PackageIdPlayerFacing, RaritiesMod.PackageId,
                    StringComparison.OrdinalIgnoreCase)) continue;

            foreach (var node in tree.nodes)
            {
                if (node.researchPrerequisites.NullOrEmpty()) continue;
                string projects = string.Join(", ", node.researchPrerequisites.Select(project => project.LabelCap.ToString()));
                node.description += $"\n\n{"Research".Translate()} — {projects}";
            }
        }
    }
}
