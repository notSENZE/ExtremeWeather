using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class StormMovementPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovementContext), nameof(MovementContext.DirectApplyMotion));

    [PatchPrefix]
    private static void Prefix(MovementContext __instance, ref Vector3 __0)
    {
        if (WeatherRuntime.TryGetMovementSpeedMultiplier(__instance._player, __instance, out var multiplier))
        {
            // Apply resistance to horizontal movement; leave gravity unchanged.
            __0.x *= multiplier;
            __0.z *= multiplier;
        }
    }
}
