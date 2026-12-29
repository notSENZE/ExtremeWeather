using System;
using System.IO;
using Audio.AmbientSubsystem;
using Comfort.Common;
using EFT;
using EFT.Weather;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Attributes;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SenzeExtremeWeather;

public sealed class WeatherRuntime : MonoBehaviour
{
    public WeatherRuntime(IntPtr pointer) : base(pointer)
    {
    }

    private BepInEx.Logging.ManualLogSource Logger;
    internal const string PluginGuid = "com.senze.extremeweather";
    internal const string PluginName = "Senze - Extreme Weather";
    internal const string PluginVersion = "1.3.19";

    internal static WeatherRuntime Instance { get; private set; }
    internal static ExtremeWeatherConfig Settings { get; private set; }

    private readonly List<ModulePatch> _patches = new List<ModulePatch>();
    private ThunderAudio _thunderAudio;
    private LightningEffects _lightning;
    private RainEnhancer _rainEnhancer;
    private SnowEnhancer _snowEnhancer;
    private WindEnhancer _windEnhancer;
    private SevereWeatherOverlay _weatherOverlay;
    private BodycamInterferenceBridge _bodycamInterference;
    private StormMovementController _stormMovement;
    private WeatherControlService _weatherControls;
    private WeatherControlMenu _weatherMenu;
    private bool _winterOutbreakInstalled;
    private bool _winterOutbreakWasInControl;
    private bool _effectsWereAllowed;
    private bool _wasInRaid;

    internal static bool WinterOutbreakControlsWinter => Instance != null
        && Instance._winterOutbreakInstalled && WeatherSeason.IsWinter;

    internal static bool TimeControlsAllowed => Instance != null && Settings != null
        && Settings.Enabled.Value && IsActiveRaid();

    internal static bool EffectsAllowed => TimeControlsAllowed && !WinterOutbreakControlsWinter;

    private static bool IsActiveRaid()
    {
        var world = Singleton<GameWorld>.Instance;
        return world != null && !(world is HideoutGameWorld) && !(world is NarrateGameWorld)
            && Singleton<AbstractGame>.Instance?.Status == GameStatus.Started;
    }
    internal float SnowEnhancement { get; private set; }

    private bool _extremeEffectsRequested;
    private bool _extremeActivationQueued;
    private float _gameplayStormStrength;
    private float _hearingDebugUntil;
    private float _movementDebugUntil;
    private float _fogDensityMultiplier = 1f;

    internal static bool TryGetMaximumStormBotVision(out float maximumDistance)
    {
        maximumDistance = 0f;
        if (!EffectsAllowed)
        {
            return false;
        }

        maximumDistance = Settings.MaximumStormBotVision.Value;
        if (maximumDistance <= 0f)
        {
            return false;
        }

        var controller = WeatherController.Instance;
        var debug = controller != null ? controller.WeatherDebug : null;
        if (debug == null || !debug.Enabled)
        {
            return false;
        }

        var maximumFog = debug.Fog >= 0.34f;
        var maximumPrecipitation = debug.Rain >= 0.99f
            && (Instance._extremeEffectsRequested
                || Instance._weatherControls?.MaximumStormIntensityActive == true);
        return maximumFog || maximumPrecipitation;
    }

    internal static bool TryGetBotHearingModifier(
        IPlayer soundSource,
        AISoundType soundType,
        out float modifier)
    {
        modifier = 1f;
        if (!EffectsAllowed)
        {
            return false;
        }

        var strength = Instance.GetHearingEffectStrength();
        var maximumReduction = Settings.MaximumStormBotHearingReduction.Value / 100f;
        if (strength <= 0.001f || maximumReduction <= 0f)
        {
            return false;
        }

        var reduction = maximumReduction * strength;
        if (soundSource?.AIData != null && soundSource.AIData.EnvironmentId != 0)
        {
            reduction *= 0.35f;
        }

        if (soundType == AISoundType.gun)
        {
            reduction *= 0.25f;
        }
        else if (soundType == AISoundType.silencedGun)
        {
            reduction *= 0.65f;
        }

        modifier = 1f - Mathf.Clamp(reduction, 0f, 0.9f);
        return modifier < 0.999f;
    }

    internal static bool TryGetMovementSpeedMultiplier(
        Player player,
        MovementContext movementContext,
        out float multiplier)
    {
        multiplier = 1f;
        return EffectsAllowed
            && Instance._stormMovement.TryGetSpeedMultiplier(player, movementContext, out multiplier);
    }

    internal static bool TryGetFogDensityMultiplier(out float multiplier)
    {
        multiplier = Instance?._fogDensityMultiplier ?? 1f;
        return EffectsAllowed
            && multiplier > 1.001f;
    }

    [HideFromIl2Cpp]
    internal void Initialize(ConfigFile config, BepInEx.Logging.ManualLogSource logger)
    {
        Instance = this;
        Logger = logger;

        Settings = new ExtremeWeatherConfig(config, RefreshNativeWeatherAudio);
        _winterOutbreakInstalled = IL2CPPChainloader.Instance.Plugins.ContainsKey("com.harmonyzt.winteroutbreak");
        if (_winterOutbreakInstalled)
        {
            Logger.LogInfo("WinterOutbreak detected: Extreme Weather yields all effects during winter raids.");
        }
        _weatherControls = new WeatherControlService(Settings, ActivateExtremeEffectsNow);
        _thunderAudio = new ThunderAudio(Settings, Logger, this);
        _weatherOverlay = gameObject.AddComponent<SevereWeatherOverlay>();
        _weatherOverlay.Initialize(Settings, Logger);
        _bodycamInterference = new BodycamInterferenceBridge(Logger);
        _stormMovement = new StormMovementController();
        _lightning = new LightningEffects(
            Settings,
            _thunderAudio,
            _weatherOverlay,
            _bodycamInterference);
        _weatherMenu = new WeatherControlMenu(_weatherControls, _lightning);
        _rainEnhancer = new RainEnhancer();
        _snowEnhancer = new SnowEnhancer();
        _windEnhancer = new WindEnhancer();

        _patches.AddRange(new ModulePatch[]
        {
            new WindVolumePatch(), new RainVolumePatch(), new BotVisionPatch(),
            new BotHearingSensorPatch(), new ScatteringFogDensityPatch(),
            new StormMovementPatch(), new WindPlantShaderPatch(),
            new RainControllerPatch(), new SnowControllerPatch(),
            new LegacyScatteringFogDensityPatch(), new AtmosphereFogDensityPatch(),
        });
        foreach (var patch in _patches)
        {
            patch.Enable();
        }

        var audioDirectory = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? BepInEx.Paths.PluginPath, "Audio");
        var lightningTextureDirectory = Path.Combine(
            Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? BepInEx.Paths.PluginPath,
            "Lightning Bolt Textures");
        StartCoroutine(_thunderAudio.LoadClips(audioDirectory));
        StartCoroutine(_weatherOverlay.LoadLightningTextures(lightningTextureDirectory));
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded.");
    }

    public void Update()
    {
        bool inRaid = IsActiveRaid();
        bool effectsAllowed = EffectsAllowed;
        bool winterControlled = inRaid && WinterOutbreakControlsWinter;
        if (winterControlled != _winterOutbreakWasInControl)
        {
            Logger.LogInfo(winterControlled
                ? "WinterOutbreak controls winter: all Extreme Weather effects are suspended."
                : "WinterOutbreak winter suspension ended.");
            RefreshNativeWeatherAudio();
            _winterOutbreakWasInControl = winterControlled;
        }
        if (!_effectsWereAllowed && effectsAllowed)
        {
            _weatherControls.BeginRaid();
        }

        if ((_effectsWereAllowed && !effectsAllowed) || (_wasInRaid && !inRaid))
        {
            _weatherControls.ReleaseControlledWeather();
            _weatherMenu.Reset();
            _weatherControls.ResetRaidState();
            _lightning.Reset();
            _rainEnhancer.Restore();
            _snowEnhancer.Restore();
            _windEnhancer.Restore();
            _stormMovement.Reset();
            _weatherOverlay.ResetEffects();
            _extremeEffectsRequested = false;
            _extremeActivationQueued = false;
            _gameplayStormStrength = 0f;
            _hearingDebugUntil = 0f;
            _movementDebugUntil = 0f;
            _fogDensityMultiplier = 1f;
            SnowEnhancement = 0f;
            WeatherPrecipitation.Controller = null;
            WeatherPrecipitation.RainBeforeSeason = 0f;
        }
        _effectsWereAllowed = effectsAllowed;
        _wasInRaid = inRaid;

        if (effectsAllowed)
        {
            _weatherControls.UpdateAutomaticStorm();
        }

        if (!Settings.DebugMenuEnabled.Value && _weatherMenu.IsVisible)
        {
            _weatherMenu.SetVisible(false);
        }

        var shortcut = Settings.MenuToggleKey.Value;
        if (Settings.DebugMenuEnabled.Value
            && shortcut.MainKey != KeyCode.None
            && shortcut.IsDown())
        {
            if (!inRaid)
            {
                Logger.LogWarning("Menu was not opened because no raid is active.");
                return;
            }

            if (WeatherController.Instance == null)
            {
                Logger.LogWarning("Menu was not opened because this location has no dynamic WeatherController.");
                return;
            }

            _weatherMenu.SetVisible(!_weatherMenu.IsVisible);
        }

        if (effectsAllowed)
        {
            ProcessQueuedEffects();
            UpdateStormEffects();
        }
    }

    public void OnGUI()
    {
        _weatherMenu?.Draw();
    }

    private void UpdateStormEffects()
    {
        var controller = WeatherController.Instance;
        if (!Settings.Enabled.Value || controller == null || controller.WeatherDebug == null)
        {
            _lightning.Update(0f, false);
            _rainEnhancer.Restore();
            _snowEnhancer.Restore();
            _windEnhancer.Restore();
            _fogDensityMultiplier = 1f;
            SnowEnhancement = 0f;
            UpdateGameplayEffects(0f);
            return;
        }

        var debug = controller.WeatherDebug;
        var controlledWeather = debug.Enabled;
        if (_extremeEffectsRequested
            && (!controlledWeather || debug.Rain < 0.8f || debug.LightningThunderProbability < 0.01f))
        {
            _extremeEffectsRequested = false;
        }

        var rainStrength = controlledWeather ? Mathf.Clamp01(debug.Rain) : 0f;
        var winter = WeatherSeason.IsWinter;
        var automaticSequence = _weatherControls.AutomaticSequenceControlsEffects;
        var automaticEffectStrength = _weatherControls.AutomaticEffectStrength;
        var rainEnhancementStrength = automaticSequence
            ? automaticEffectStrength
            : rainStrength;
        SnowEnhancement = winter ? Mathf.Clamp(Settings.ExtraSnowVisuals.Value / 100f, 0f, 2f) * rainEnhancementStrength : 0f;
        var lightningStrength = automaticSequence
            ? automaticEffectStrength
            : controlledWeather
                ? Mathf.Max(Mathf.Clamp01(debug.LightningThunderProbability), rainStrength)
                : 0f;
        var lightningActive = controlledWeather
            && Settings.LightningEnabled.Value
            && !winter
            && (automaticSequence
                ? _weatherControls.AutomaticThunderActive
                : _extremeEffectsRequested
                    || (debug.CloudDensity >= Settings.LightningCloudThreshold.Value - 0.01f
                        && debug.LightningThunderProbability > 0.01f));

        if (controlledWeather && rainStrength > 0.01f && rainEnhancementStrength > 0.001f)
        {
            if (winter)
            {
                _rainEnhancer.Restore();
                _snowEnhancer.Apply(
                    controller,
                    rainEnhancementStrength,
                    Settings.ExtraSnowVisuals.Value,
                    Settings.StormWindVisualBoost.Value);
            }
            else
            {
                _snowEnhancer.Restore();
                _rainEnhancer.Apply(controller, rainEnhancementStrength, Settings.ExtraRainVisuals.Value,
                    Settings.ExtraRainMaximumDensityMultiplier.Value);
            }
        }
        else
        {
            _rainEnhancer.Restore();
            _snowEnhancer.Restore();
        }

        var windEnhancementStrength = automaticSequence
            ? automaticEffectStrength
            : _extremeEffectsRequested
                ? 1f
                : 0f;
        if (controlledWeather && windEnhancementStrength > 0.001f)
        {
            _windEnhancer.Apply(
                controller,
                windEnhancementStrength,
                Settings.StormWindVisualBoost.Value,
                winter);
        }
        else
        {
            _windEnhancer.Restore();
        }

        var fogStrength = controlledWeather
            ? Mathf.Clamp01(debug.Fog / 0.35f)
            : 0f;
        _fogDensityMultiplier = Mathf.Lerp(
            1f,
            Settings.StormFogDensity.Value / 100f,
            fogStrength);

        var gameplayStrength = Mathf.InverseLerp(0.45f, 1f, windEnhancementStrength);
        UpdateGameplayEffects(gameplayStrength);
        _lightning.Update(lightningStrength, lightningActive);
    }

    internal static void TriggerBotHearingTest()
    {
        if (Instance != null)
        {
            Instance._hearingDebugUntil = Time.unscaledTime + 30f;
        }
    }

    internal static void TriggerMovementResistanceTest()
    {
        if (Instance != null)
        {
            Instance._movementDebugUntil = Time.unscaledTime + 30f;
        }
    }

    private void UpdateGameplayEffects(float stormStrength)
    {
        _gameplayStormStrength = Mathf.Clamp01(stormStrength);
        var movementStrength = Time.unscaledTime < _movementDebugUntil
            ? 1f
            : _gameplayStormStrength;
        _stormMovement.Update(movementStrength, Settings.StormMovementResistance.Value);
    }

    private float GetHearingEffectStrength()
    {
        return Time.unscaledTime < _hearingDebugUntil
            ? 1f
            : _gameplayStormStrength;
    }

    internal static void ActivateExtremeEffectsNow()
    {
        if (!EffectsAllowed)
        {
            return;
        }

        Instance._extremeActivationQueued = true;
    }

    internal void ReapplyEnhancedWind()
    {
        if (EffectsAllowed)
        {
            _windEnhancer?.ReapplyShaderWind();
        }
    }

    private void ProcessQueuedEffects()
    {
        if (_extremeActivationQueued)
        {
            _extremeActivationQueued = false;
            _extremeEffectsRequested = true;

            var controller = WeatherController.Instance;
            if (WeatherSeason.IsWinter)
            {
                _snowEnhancer.Apply(
                    controller,
                    1f,
                    Settings.ExtraSnowVisuals.Value,
                    Settings.StormWindVisualBoost.Value);
            }
            else
            {
                _rainEnhancer.Apply(controller, 1f, Settings.ExtraRainVisuals.Value,
                    Settings.ExtraRainMaximumDensityMultiplier.Value);
            }
            if (!WeatherSeason.IsWinter)
            {
                _lightning.TriggerNow(1f);
            }

        }
    }

    private void OnDestroy()
    {
        _weatherMenu?.Reset();
        _rainEnhancer?.Restore();
        _snowEnhancer?.Restore();
        _windEnhancer?.Restore();
        _stormMovement?.Reset();
        _lightning?.Dispose();
        _thunderAudio?.Dispose();
        foreach (var patch in _patches)
        {
            patch.Disable();
        }
        Settings = null;
        Instance = null;
        WeatherPrecipitation.Controller = null;
    }

    private static void RefreshNativeWeatherAudio()
    {
        foreach (var rainBlender in UnityEngine.Object.FindObjectsOfType<PrecipitationAmbientBlender>())
        {
            rainBlender.StartCrossfader(0.2f, 1f);
        }

        foreach (var windBlender in UnityEngine.Object.FindObjectsOfType<WindAmbientBlender>())
        {
            windBlender.UpdateWindSound(true);
        }
    }
}
