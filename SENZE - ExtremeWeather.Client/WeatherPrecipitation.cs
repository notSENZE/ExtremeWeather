using System.Reflection;
using BepInEx.Unity.IL2CPP;
using EFT.CameraControl;
using EFT.Weather;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

internal static class WeatherPrecipitation
{
    internal static PrecipitationController Controller;
    internal static float RainBeforeSeason;

    internal static bool IsCameraOutside
    {
        get
        {
            var camera = WeatherController.Instance?.PlayerCamera;
            return Controller != null && camera != null && Controller.CheckIfCameraUnderRain(camera.transform);
        }
    }

    internal static bool SeasonsRestoredInstalled => IL2CPPChainloader.Instance.Plugins.ContainsKey("com.fums.seasonsrestored");
}

internal sealed class RainControllerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PrecipitationController), nameof(PrecipitationController.ControlRain));

    [PatchPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(PrecipitationController __instance, ref float rain)
    {
        WeatherPrecipitation.Controller = __instance;
        WeatherPrecipitation.RainBeforeSeason = rain;
        if (WeatherRuntime.EffectsAllowed && WeatherSeason.IsWinter && !WeatherPrecipitation.SeasonsRestoredInstalled)
        {
            rain = 0f;
        }
    }
}

internal sealed class SnowControllerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PrecipitationController), nameof(PrecipitationController.ControlSnow));

    [PatchPrefix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyAfter("com.fums.seasonsrestored")]
    private static void Prefix(PrecipitationController __instance, ref float precipitation)
    {
        WeatherPrecipitation.Controller = __instance;
        if (!WeatherRuntime.EffectsAllowed || !WeatherSeason.IsWinter)
        {
            return;
        }

        // SeasonsRestored owns the season and its snowfall setting, including zero.
        if (!WeatherPrecipitation.SeasonsRestoredInstalled)
        {
            precipitation = WeatherPrecipitation.RainBeforeSeason;
        }
        var flakes = __instance._snowFlakes;
        if (!WeatherPrecipitation.SeasonsRestoredInstalled && flakes != null && precipitation > 0f)
        {
            if (!flakes.gameObject.activeSelf)
            {
                flakes.gameObject.SetActive(true);
            }
            flakes.enabled = true;
            __instance.ApplySurfaceSnow(true);
        }
    }

    [PatchPostfix]
    private static void Postfix(PrecipitationController __instance)
    {
        if (!WeatherRuntime.EffectsAllowed || !WeatherSeason.IsWinter)
        {
            return;
        }
        var flakes = __instance._snowFlakes;
        var extra = WeatherRuntime.Instance.SnowEnhancement;
        if (extra <= 0f || flakes == null || !flakes.enabled || !flakes.gameObject.activeSelf)
        {
            return;
        }

        // The native shader interpolation accepts values above one without resizing the meshes.
        flakes.Intensity *= 1f + extra;
        flakes.ApplyIntensity();
    }
}
