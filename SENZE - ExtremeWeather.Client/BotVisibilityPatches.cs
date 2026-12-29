using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class BotVisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LookSensor), nameof(LookSensor.CalcVisibleDistance));

    [PatchPostfix]
    private static void Postfix(LookSensor __instance)
    {
        if (WeatherRuntime.TryGetMaximumStormBotVision(out var maximumDistance))
        {
            __instance._VisibleDist_k__BackingField = Mathf.Min(__instance._VisibleDist_k__BackingField, maximumDistance);
            __instance._ClearVisibleDist_k__BackingField = Mathf.Min(__instance._ClearVisibleDist_k__BackingField, maximumDistance);
        }
    }
}
