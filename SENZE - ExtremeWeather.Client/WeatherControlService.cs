using System;
using Comfort.Common;
using EFT;
using EFT.Weather;
using EFT.CameraControl;
using UnityEngine;

namespace SenzeExtremeWeather;

internal struct ControlledWeather
{
    internal bool DebugEnabled;
    internal float CloudDensity;
    internal float Fog;
    internal float Rain;
    internal float ThunderProbability;
    internal float Temperature;
    internal float WindMagnitude;
    internal EWindDirection WindDirection;
    internal Vector2 TopWindDirection;

    internal static ControlledWeather Clear()
    {
        return Create(-0.65f, 0f, 0f, 0f, 16f, 0.12f);
    }

    internal static ControlledWeather Overcast()
    {
        return Create(1f, 0.08f, 0f, 0f, 9f, 0.42f);
    }

    internal static ControlledWeather Rainy()
    {
        return Create(1f, 0.12f, 0.7f, 0.18f, 7f, 0.68f);
    }

    internal static ControlledWeather Foggy()
    {
        return Create(0.7f, 0.35f, 0.08f, 0f, 8f, 0.12f);
    }

    internal static ControlledWeather Snowy()
    {
        return Create(1f, 0.16f, 0.82f, 0.12f, -14f, 0.58f);
    }

    internal static ControlledWeather ExtremeStorm()
    {
        return Create(1f, 0.35f, 1f, 1f, 2f, 1f);
    }

    internal static ControlledWeather FromCurve(IWeatherCurve curve)
    {
        return new ControlledWeather
        {
            DebugEnabled = true,
            CloudDensity = curve.Cloudiness,
            Fog = curve.Fog,
            Rain = curve.Rain,
            ThunderProbability = 0f,
            Temperature = curve.Temperature,
            WindMagnitude = Mathf.Clamp01(curve.Wind.magnitude),
            WindDirection = FindClosestDirection(curve.Wind),
            TopWindDirection = curve.TopWind,
        };
    }

    internal static ControlledWeather Lerp(ControlledWeather start, ControlledWeather end, float amount)
    {
        amount = Mathf.Clamp01(amount);
        return new ControlledWeather
        {
            DebugEnabled = true,
            CloudDensity = Mathf.Lerp(start.CloudDensity, end.CloudDensity, amount),
            Fog = Mathf.Lerp(start.Fog, end.Fog, amount),
            Rain = Mathf.Lerp(start.Rain, end.Rain, amount),
            ThunderProbability = Mathf.Lerp(start.ThunderProbability, end.ThunderProbability, amount),
            Temperature = Mathf.Lerp(start.Temperature, end.Temperature, amount),
            WindMagnitude = Mathf.Lerp(start.WindMagnitude, end.WindMagnitude, amount),
            WindDirection = amount < 0.35f ? start.WindDirection : end.WindDirection,
            TopWindDirection = Vector2.Lerp(start.TopWindDirection, end.TopWindDirection, amount),
        };
    }

    private static ControlledWeather Create(float cloudDensity, float fog, float rain,
        float thunderProbability, float temperature, float windMagnitude)
    {
        return new ControlledWeather
        {
            DebugEnabled = true,
            CloudDensity = cloudDensity,
            Fog = fog,
            Rain = rain,
            ThunderProbability = thunderProbability,
            Temperature = temperature,
            WindMagnitude = windMagnitude,
            WindDirection = EWindDirection.North,
            TopWindDirection = Vector2.down,
        };
    }

    private static EWindDirection FindClosestDirection(Vector2 wind)
    {
        if (wind.sqrMagnitude < 0.0001f)
        {
            return EWindDirection.North;
        }

        var normalizedWind = wind.normalized;
        var closestDirection = EWindDirection.North;
        var closestDot = float.MinValue;
        for (var index = 1; index < WeatherNode.WindDirections.Length; index++)
        {
            var dot = Vector2.Dot(normalizedWind, WeatherNode.WindDirections[index]);
            if (dot > closestDot)
            {
                closestDot = dot;
                closestDirection = (EWindDirection)index;
            }
        }

        return closestDirection;
    }
}

internal sealed class WeatherControlService
{
    private enum AutomaticStormPhase
    {
        None,
        WaitingForWeather,
        DevelopmentDelay,
        Building,
        ThunderDelay,
        Peak,
        Complete,
    }

    private const float WeatherCheckInterval = 2f;
    private const float ManualWeatherRollDelay = 2f;
    private const float DevelopmentDelayMinimumSeconds = 180f;
    private const float DevelopmentDelayMaximumSeconds = 240f;
    private const float BuildUpMinimumSeconds = 180f;
    private const float BuildUpMaximumSeconds = 300f;
    private const float ThunderDelaySeconds = 120f;

    private readonly ExtremeWeatherConfig _settings;
    private readonly Action _activateExtremeEffects;
    private ControlledWeather _restoreWeather;
    private ControlledWeather _phaseStartWeather;
    private ControlledWeather _phaseTargetWeather;
    private AutomaticStormPhase _automaticPhase;
    private bool _automaticRollResolved;
    private bool _manualPrecipitationPending;
    private bool _hasRestoreWeather;
    private float _phaseStartedAt;
    private float _phaseEndsAt;

    internal WeatherControlService(
        ExtremeWeatherConfig settings,
        Action activateExtremeEffects)
    {
        _settings = settings;
        _activateExtremeEffects = activateExtremeEffects;
    }

    internal string AutomaticStormStatus { get; private set; } = "Waiting for raid";
    internal float AutomaticEffectStrength { get; private set; }
    internal bool AutomaticSequenceControlsEffects =>
        (_automaticPhase == AutomaticStormPhase.WaitingForWeather && _manualPrecipitationPending)
        || _automaticPhase == AutomaticStormPhase.DevelopmentDelay
        || _automaticPhase == AutomaticStormPhase.Building
        || _automaticPhase == AutomaticStormPhase.ThunderDelay
        || _automaticPhase == AutomaticStormPhase.Peak;
    internal bool AutomaticThunderActive => _automaticPhase == AutomaticStormPhase.Peak;
    internal bool MaximumStormIntensityActive =>
        _automaticPhase == AutomaticStormPhase.ThunderDelay
        || _automaticPhase == AutomaticStormPhase.Peak;

    internal bool TryReadCurrent(out ControlledWeather state)
    {
        state = default;
        var controller = WeatherController.Instance;
        var debug = controller?.WeatherDebug;
        if (debug == null)
        {
            return false;
        }

        state.DebugEnabled = debug.Enabled;
        state.CloudDensity = debug.CloudDensity;
        state.Fog = debug.Fog;
        state.Rain = debug.Rain;
        state.ThunderProbability = debug.LightningThunderProbability;
        state.Temperature = ReadTemperature(debug);
        state.WindMagnitude = debug.WindMagnitude;
        state.WindDirection = debug.WindDirection;
        state.TopWindDirection = ReadTopWind(debug);
        return true;
    }

    internal bool TryReadVisibleWeather(out ControlledWeather state)
    {
        if (TryReadCurrent(out state) && state.DebugEnabled)
        {
            OverrideWithRenderedPrecipitation(ref state);
            return true;
        }

        return TryReadNativeWeather(out state);
    }

    internal bool Apply(ControlledWeather state, bool rememberCurrent = true,
        bool preserveAutomaticStorm = false)
    {
        if (!WeatherRuntime.EffectsAllowed)
        {
            return false;
        }
        var automaticStormWasRunning = IsAutomaticStormRunning();
        if (automaticStormWasRunning && !preserveAutomaticStorm)
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            _manualPrecipitationPending = false;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Automatic storm stopped by manual weather";
        }

        var applied = ApplyState(state, rememberCurrent);
        if (applied && !automaticStormWasRunning)
        {
            ScheduleManualPrecipitationRoll(state);
        }

        return applied;
    }

    internal bool ApplyExtremeStorm()
    {
        if (!WeatherRuntime.EffectsAllowed)
        {
            return false;
        }
        _automaticRollResolved = true;
        _manualPrecipitationPending = false;
        var target = ControlledWeather.ExtremeStorm();
        if (!ApplyState(target, true))
        {
            return false;
        }

        _phaseTargetWeather = target;
        _automaticPhase = AutomaticStormPhase.Peak;
        AutomaticEffectStrength = 1f;
        AutomaticStormStatus = "Manual extreme storm at 100% until raid end";
        _activateExtremeEffects();
        return true;
    }

    internal bool RestoreDynamicWeather()
    {
        if (!WeatherRuntime.EffectsAllowed)
        {
            return false;
        }
        _manualPrecipitationPending = false;
        AutomaticEffectStrength = 0f;
        var restored = RestoreDynamicWeatherState();
        if (_settings.Enabled.Value
            && _settings.AutomaticStormsEnabled.Value
            && !_automaticRollResolved)
        {
            _automaticPhase = AutomaticStormPhase.WaitingForWeather;
            _phaseEndsAt = Time.unscaledTime + WeatherCheckInterval;
            AutomaticStormStatus = "Waiting for rain or snow";
        }
        else
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticStormStatus = "Dynamic weather";
        }

        return restored;
    }

    internal void BeginRaid()
    {
        _hasRestoreWeather = false;
        _automaticRollResolved = false;
        _manualPrecipitationPending = false;
        AutomaticEffectStrength = 0f;
        if (!_settings.Enabled.Value || !_settings.AutomaticStormsEnabled.Value)
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticStormStatus = "Automatic storms disabled";
            return;
        }

        _automaticPhase = AutomaticStormPhase.WaitingForWeather;
        _phaseEndsAt = Time.unscaledTime + WeatherCheckInterval;
        AutomaticStormStatus = "Waiting for rain or snow";
    }

    internal void UpdateAutomaticStorm()
    {
        if (_automaticPhase == AutomaticStormPhase.None
            || _automaticPhase == AutomaticStormPhase.Complete)
        {
            return;
        }

        if (!_settings.Enabled.Value || !_settings.AutomaticStormsEnabled.Value)
        {
            if (_automaticPhase == AutomaticStormPhase.Building
                || _automaticPhase == AutomaticStormPhase.ThunderDelay
                || _automaticPhase == AutomaticStormPhase.Peak)
            {
                RestoreDynamicWeatherState();
            }

            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Automatic storms disabled";
            return;
        }

        switch (_automaticPhase)
        {
            case AutomaticStormPhase.WaitingForWeather:
                EvaluateInitialWeather();
                break;
            case AutomaticStormPhase.DevelopmentDelay:
                UpdateDevelopmentDelay();
                break;
            case AutomaticStormPhase.Building:
                UpdateBuildUp();
                break;
            case AutomaticStormPhase.ThunderDelay:
                UpdateThunderDelay();
                break;
            case AutomaticStormPhase.Peak:
                UpdatePeak();
                break;
        }
    }

    internal bool SetTime(int hour, int minute)
    {
        if (!WeatherRuntime.TimeControlsAllowed)
        {
            return false;
        }

        var gameWorld = Singleton<GameWorld>.Instance;
        var gameDateTime = gameWorld?.GameDateTime;
        if (gameDateTime == null)
        {
            return false;
        }

        var current = gameDateTime.Calculate();
        var target = new DateTime(
            current.Year,
            current.Month,
            current.Day,
            Mathf.Clamp(hour, 0, 23),
            Mathf.Clamp(minute, 0, 59),
            0,
            (DateTimeKind)(int)current.Kind);

        var controller = WeatherController.Instance;
        if (controller != null && controller.WeatherDebug != null)
        {
            if (controller.WeatherDebug.Date == null)
            {
                controller.WeatherDebug.Date = new TOD_CycleParameters();
            }
            controller.WeatherDebug.Date.DateTime = new Il2CppSystem.DateTime(target.Ticks, (Il2CppSystem.DateTimeKind)(int)target.Kind);
            controller.UpdateDateTime(new Il2CppSystem.DateTime(target.Ticks, (Il2CppSystem.DateTimeKind)(int)target.Kind));
        }

        gameDateTime.ResetForce(new Il2CppSystem.DateTime(target.Ticks, (Il2CppSystem.DateTimeKind)(int)target.Kind));
        if (TOD_Sky.Instantiated && TOD_Sky.Instance?.Cycle != null)
        {
            TOD_Sky.Instance.Cycle.DateTime = new Il2CppSystem.DateTime(target.Ticks, (Il2CppSystem.DateTimeKind)(int)target.Kind);
        }
        return true;
    }

    internal bool TryGetCurrentTime(out DateTime current)
    {
        current = default;
        if (!Singleton<GameWorld>.Instantiated)
        {
            return false;
        }

        var gameDateTime = Singleton<GameWorld>.Instance?.GameDateTime;
        if (gameDateTime == null)
        {
            return false;
        }

        var date = gameDateTime.Calculate();
        current = new DateTime(date.Ticks, (DateTimeKind)(int)date.Kind);
        return true;
    }

    internal void ResetRaidState()
    {
        _hasRestoreWeather = false;
        _automaticRollResolved = false;
        _manualPrecipitationPending = false;
        AutomaticEffectStrength = 0f;
        _automaticPhase = AutomaticStormPhase.None;
        AutomaticStormStatus = "Waiting for raid";
    }

    internal void ReleaseControlledWeather()
    {
        if (_hasRestoreWeather)
        {
            RestoreDynamicWeatherState();
        }
    }

    private void EvaluateInitialWeather()
    {
        if (Time.unscaledTime < _phaseEndsAt)
        {
            return;
        }

        _phaseEndsAt = Time.unscaledTime + WeatherCheckInterval;

        if (_manualPrecipitationPending)
        {
            _manualPrecipitationPending = false;
            if (TryReadCurrent(out var manualWeather)
                && manualWeather.DebugEnabled
                && manualWeather.Rain > 0f)
            {
                RollAutomaticStorm(manualWeather);
            }
            return;
        }

        var controller = WeatherController.Instance;
        if (controller == null || controller.WeatherDebug == null || controller.WeatherCurve == null)
        {
            AutomaticStormStatus = "Waiting for weather controller";
            return;
        }

        if (!TryReadVisibleWeather(out var currentWeather))
        {
            AutomaticStormStatus = "Waiting for visible weather";
            return;
        }

        if (currentWeather.Rain <= 0f)
        {
            AutomaticStormStatus = "Waiting for rain or snow";
            return;
        }

        RollAutomaticStorm(currentWeather);
    }

    private void UpdateDevelopmentDelay()
    {
        AutomaticEffectStrength = 0f;
        AutomaticStormStatus = $"Storm selected - intensification in {FormatRemainingTime()}";
        if (Time.unscaledTime < _phaseEndsAt)
        {
            return;
        }

        if (TryReadVisibleWeather(out var visibleWeather))
        {
            _phaseStartWeather = visibleWeather;
        }

        _phaseStartWeather.DebugEnabled = true;
        _phaseTargetWeather = CreateAutomaticStormTarget(_phaseStartWeather);
        _phaseStartedAt = Time.unscaledTime;
        _phaseEndsAt = _phaseStartedAt
            + UnityEngine.Random.Range(BuildUpMinimumSeconds, BuildUpMaximumSeconds);
        _automaticPhase = AutomaticStormPhase.Building;
        ApplyState(_phaseStartWeather, false);
        AutomaticStormStatus = $"{Capitalize(WeatherSeason.PrecipitationName)} and wind intensifying";
    }

    private void UpdateBuildUp()
    {
        var progress = PhaseProgress();
        var smoothed = Mathf.SmoothStep(0f, 1f, progress);
        var buildingWeather = ControlledWeather.Lerp(_phaseStartWeather, _phaseTargetWeather, smoothed);
        buildingWeather.ThunderProbability = 0f;
        ApplyState(buildingWeather, false);
        AutomaticEffectStrength = smoothed;
        AutomaticStormStatus =
            $"{Capitalize(WeatherSeason.PrecipitationName)} and wind intensifying {Mathf.RoundToInt(progress * 100f)}%";

        if (progress < 1f)
        {
            return;
        }

        _phaseStartedAt = Time.unscaledTime;
        _phaseEndsAt = _phaseStartedAt + ThunderDelaySeconds;
        _automaticPhase = AutomaticStormPhase.ThunderDelay;
        AutomaticEffectStrength = 1f;
        var stormWithoutThunder = _phaseTargetWeather;
        stormWithoutThunder.ThunderProbability = 0f;
        ApplyState(stormWithoutThunder, false);
        AutomaticStormStatus = WeatherSeason.IsWinter ? "Severe snowstorm" : "Severe storm - thunder approaching";
    }

    private void UpdateThunderDelay()
    {
        var stormWithoutThunder = _phaseTargetWeather;
        stormWithoutThunder.ThunderProbability = 0f;
        ApplyState(stormWithoutThunder, false);
        AutomaticEffectStrength = 1f;
        AutomaticStormStatus = WeatherSeason.IsWinter
            ? "Severe snowstorm" : $"Severe storm - thunder in {FormatRemainingTime()}";
        if (Time.unscaledTime < _phaseEndsAt)
        {
            return;
        }

        _automaticPhase = AutomaticStormPhase.Peak;
        ApplyState(_phaseTargetWeather, false);
        AutomaticStormStatus = "Full extreme storm until raid end";
        _activateExtremeEffects();
    }

    private void UpdatePeak()
    {
        ApplyState(_phaseTargetWeather, false);
        AutomaticEffectStrength = 1f;
        AutomaticStormStatus = "Full extreme storm until raid end";
    }

    private bool TryReadNativeWeather(out ControlledWeather state)
    {
        state = default;
        var controller = WeatherController.Instance;
        if (controller == null || controller.WeatherCurve == null)
        {
            return false;
        }

        state = ControlledWeather.FromCurve(controller.WeatherCurve);
        OverrideWithRenderedPrecipitation(ref state);
        return true;
    }

    private static void OverrideWithRenderedPrecipitation(ref ControlledWeather state)
    {
        var controller = WeatherController.Instance;
        if (controller != null && WeatherPrecipitation.Controller != null)
        {
            state.Rain = Mathf.Clamp01(WeatherSeason.IsWinter
                ? PrecipitationController.SnowIntensity
                : PrecipitationController.Intensity);
        }
    }

    private bool ApplyState(ControlledWeather state, bool rememberCurrent)
    {
        var controller = WeatherController.Instance;
        var debug = controller?.WeatherDebug;
        if (debug == null)
        {
            return false;
        }

        if (rememberCurrent)
        {
            CaptureRestoreWeather();
        }

        debug.CloudDensity = Mathf.Clamp(state.CloudDensity, -1f, 1f);
        debug.Fog = Mathf.Clamp(state.Fog, 0f, 0.35f);
        debug.Rain = Mathf.Clamp01(state.Rain);
        debug.LightningThunderProbability = WeatherSeason.IsWinter ? 0f : Mathf.Clamp01(state.ThunderProbability);
        debug.WindMagnitude = Mathf.Clamp01(state.WindMagnitude);
        debug.WindDirection = state.WindDirection;
        WriteAdditionalWeather(debug, state.Temperature, state.TopWindDirection);
        debug.Enabled = state.DebugEnabled;
        return true;
    }

    private void CaptureRestoreWeather()
    {
        if (!_hasRestoreWeather && TryReadCurrent(out var current))
        {
            _restoreWeather = current;
            _hasRestoreWeather = true;
        }
    }

    private bool RestoreDynamicWeatherState()
    {
        if (_hasRestoreWeather)
        {
            var restored = ApplyState(_restoreWeather, false);
            _hasRestoreWeather = false;
            return restored;
        }

        var controller = WeatherController.Instance;
        var debug = controller?.WeatherDebug;
        if (debug == null)
        {
            return false;
        }

        debug.Enabled = false;
        return true;
    }

    private void ScheduleManualPrecipitationRoll(ControlledWeather state)
    {
        if (!_settings.Enabled.Value || !_settings.AutomaticStormsEnabled.Value)
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Manual weather active";
            return;
        }

        if (_automaticRollResolved)
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Manual weather active";
            return;
        }

        if (state.Rain <= 0f)
        {
            _manualPrecipitationPending = false;
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Manual weather active";
            return;
        }

        _manualPrecipitationPending = true;
        _automaticPhase = AutomaticStormPhase.WaitingForWeather;
        _phaseEndsAt = Time.unscaledTime + ManualWeatherRollDelay;
        AutomaticEffectStrength = 0f;
        AutomaticStormStatus = "Manual rain detected - storm roll pending";
    }

    private void RollAutomaticStorm(ControlledWeather currentWeather)
    {
        _automaticRollResolved = true;
        var roll = UnityEngine.Random.Range(0f, 100f);
        var chance = Mathf.Clamp(_settings.AutomaticStormChance.Value, 0f, 100f);
        if (chance < 100f && roll >= chance)
        {
            _automaticPhase = AutomaticStormPhase.Complete;
            AutomaticEffectStrength = 0f;
            AutomaticStormStatus = "Rain detected, storm not selected";
            return;
        }

        CaptureRestoreWeather();
        _phaseStartWeather = currentWeather;
        _phaseTargetWeather = CreateAutomaticStormTarget(currentWeather);
        _phaseStartedAt = Time.unscaledTime;
        _phaseEndsAt = _phaseStartedAt
            + UnityEngine.Random.Range(DevelopmentDelayMinimumSeconds, DevelopmentDelayMaximumSeconds);
        _automaticPhase = AutomaticStormPhase.DevelopmentDelay;
        AutomaticEffectStrength = 0f;
        AutomaticStormStatus = "Storm selected - rain remains steady";
    }

    private bool IsAutomaticStormRunning()
    {
        return _automaticPhase == AutomaticStormPhase.DevelopmentDelay
            || _automaticPhase == AutomaticStormPhase.Building
            || _automaticPhase == AutomaticStormPhase.ThunderDelay
            || _automaticPhase == AutomaticStormPhase.Peak;
    }

    private static ControlledWeather CreateAutomaticStormTarget(ControlledWeather initialWeather)
    {
        var target = ControlledWeather.ExtremeStorm();
        target.Temperature = initialWeather.Temperature;
        var direction = UnityEngine.Random.Range(1, WeatherNode.WindDirections.Length);
        target.WindDirection = (EWindDirection)direction;
        target.TopWindDirection = WeatherNode.WindDirections[direction];
        return target;
    }

    private float PhaseProgress()
    {
        return Mathf.InverseLerp(_phaseStartedAt, _phaseEndsAt, Time.unscaledTime);
    }

    private string FormatRemainingTime()
    {
        var totalSeconds = Mathf.Max(0, Mathf.CeilToInt(_phaseEndsAt - Time.unscaledTime));
        return $"{totalSeconds / 60}:{totalSeconds % 60:00}";
    }

    private static float ReadTemperature(IWeatherDebug debug)
    {
        var current = debug.TryCast<EmptyWeatherDebugController>();
        return current != null ? current.Temperature : debug.TryCast<WeatherDebug>()?.Temperature ?? 0f;
    }

    private static Vector2 ReadTopWind(IWeatherDebug debug)
    {
        var current = debug.TryCast<EmptyWeatherDebugController>();
        return current != null ? current.TopWindDirection : debug.TryCast<WeatherDebug>()?.TopWindDirection ?? Vector2.zero;
    }

    private static void WriteAdditionalWeather(IWeatherDebug debug, float temperature, Vector2 topWind)
    {
        temperature = Mathf.Clamp(temperature, -50f, 50f);
        var current = debug.TryCast<EmptyWeatherDebugController>();
        if (current != null)
        {
            current.Temperature = temperature;
            current.TopWindDirection = topWind;
            current.TopWind = topWind;
            current.Wind = WeatherNode.WindDirections[(int)current.WindDirection] * current.WindMagnitude;
            current.Cloudiness = current.CloudDensity;
        }
        else
        {
            var legacy = debug.TryCast<WeatherDebug>();
            if (legacy != null)
            {
                legacy.Temperature = temperature;
                legacy.TopWindDirection = topWind;
            }
        }
    }

    private static string Capitalize(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return char.ToUpperInvariant(value[0]) + value.Substring(1);
    }
}
