using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SaltExtraDebug;

// Deserialization also checks visibility two frames later, bypassing Check.
// Decide at that point (not when loading started), leaving ordinary sight,
// AI and the native coroutine lifetime unchanged.
[HarmonyPatch]
internal static class WholeTileLoadedVisibility
{
    private static MethodBase TargetMethod() => AccessTools.EnumeratorMoveNext(
        AccessTools.DeclaredMethod(typeof(CullInvisible), "BadTwoFramesCoroutine"));

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo sight = AccessTools.Method(typeof(TurfCollider), nameof(TurfCollider.CanSeePlayer),
            new[] { typeof(Transform) });
        MethodInfo visibility = AccessTools.Method(typeof(WholeTileLoadedVisibility), nameof(IsVisible));
        foreach (var instruction in instructions)
            yield return instruction.Calls(sight)
                ? new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = visibility }
                : instruction;
    }

    private static bool IsVisible(Transform target) =>
        WorldTileOverview.IsActive || TurfCollider.CanSeePlayer(target);
}
