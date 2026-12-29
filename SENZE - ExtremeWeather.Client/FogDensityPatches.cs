using System.Reflection;
using EFT.Weather;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class ScatteringFogDensityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(WeatherControllerRs), "ControlScattering");

    [PatchPrefix]
    private static void Prefix(ref float __0)
    {
        if (WeatherRuntime.TryGetFogDensityMultiplier(out var multiplier))
        {
            __0 *= multiplier;
        }
    }
}

internal sealed class LegacyScatteringFogDensityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(WeatherControllerMono), "ControlScattering");

    [PatchPrefix]
    private static void Prefix(ref float __0)
    {
        if (WeatherRuntime.TryGetFogDensityMultiplier(out var multiplier))
        {
            __0 *= multiplier;
        }
    }
}

internal sealed class AtmosphereFogDensityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(WeatherControllerMono), "ControlComponents");

    [PatchPostfix]
    private static void Postfix()
    {
        if (WeatherRuntime.TryGetFogDensityMultiplier(out var multiplier) && TODSkyProvider.Instance?.Atmosphere != null)
        {
            TODSkyProvider.Instance.Atmosphere.Fogginess = Mathf.Clamp01(TODSkyProvider.Instance.Atmosphere.Fogginess * multiplier);
        }
    }
}
