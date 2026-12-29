using System.Reflection;
using Audio.AmbientSubsystem;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class WindVolumePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(WindAmbientBlender), nameof(WindAmbientBlender.GetWindClampedMagnitude));

    [PatchPostfix]
    private static void Postfix(ref float __result)
    {
        if (WeatherRuntime.EffectsAllowed)
        {
            __result = Mathf.Clamp01(__result * WeatherRuntime.Settings.WindVolume.Value / 100f);
        }
    }
}

internal sealed class RainVolumePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PrecipitationAmbientBlender), nameof(PrecipitationAmbientBlender.UpdateGlobalsVolumeMult));

    [PatchPostfix]
    private static void Postfix(PrecipitationAmbientBlender __instance)
    {
        if (!WeatherRuntime.EffectsAllowed)
        {
            return;
        }

        var volume = WeatherSeason.IsWinter ? WeatherRuntime.Settings.SnowVolume.Value : WeatherRuntime.Settings.RainVolume.Value;
        __instance._globalsVolumeMult *= volume / 100f;
    }
}
