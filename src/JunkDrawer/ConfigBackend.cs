using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace JunkDrawer;

internal enum ConfigBackendKind
{
    Fallback,
    ConfigLib,
    ConfigKit
}

/// <summary>
/// Reflection adapter for the optional ConfigKit and ConfigLib config managers.
/// No compile-time reference to either library is needed; whichever is active owns
/// ModConfig/junkdrawer.json, and our own fallback JSON backend is used otherwise.
/// </summary>
internal sealed class ConfigBackend
{
    public ConfigBackendKind Kind { get; }
    private readonly object? _system;
    private JunkDrawerConfigFlat? _flat;

    private ConfigBackend(ConfigBackendKind kind, object? system)
    {
        Kind = kind;
        _system = system;
    }

    public bool IsExternal => Kind != ConfigBackendKind.Fallback;

    public static ConfigBackend FallbackOnly { get; } = new(ConfigBackendKind.Fallback, null);

    public static ConfigBackend Detect(ICoreAPI api)
    {
        try
        {
            // ConfigLib wins when both are installed because ConfigKit stands down for it.
            if (api.ModLoader.IsModEnabled("configlib"))
            {
                var lib = api.ModLoader.GetModSystem("ConfigLib.ConfigLibModSystem");
                if (lib != null) return new ConfigBackend(ConfigBackendKind.ConfigLib, lib);
            }

            if (api.ModLoader.IsModEnabled("configkit") && !api.ModLoader.IsModEnabled("autoconfiglib"))
            {
                var kit = api.ModLoader.GetModSystem("ConfigKit.ConfigKitModSystem");
                if (kit != null) return new ConfigBackend(ConfigBackendKind.ConfigKit, kit);
            }
        }
        catch (Exception e)
        {
            api.Logger.Warning("[JunkDrawer] Config manager detection failed, using fallback JSON: {0}", e.Message);
        }
        return FallbackOnly;
    }

    public bool Register(ICoreAPI api, JunkDrawerConfig config, Action<string> onSettingChanged, Action onConfigSaved)
    {
        if (_system == null) return false;
        try
        {
            MethodInfo? method = _system.GetType().GetMethod(
                "RegisterCustomManagedConfig",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[]
                {
                    typeof(string), typeof(object), typeof(string),
                    typeof(Action), typeof(Action<string>), typeof(Action)
                },
                null);

            method ??= _system.GetType().GetMethod(
                "RegisterManagedConfig",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[]
                {
                    typeof(string), typeof(object), typeof(string),
                    typeof(Action), typeof(Action<string>), typeof(Action)
                },
                null);

            if (method == null)
            {
                api.Logger.Warning("[JunkDrawer] Config manager {0} has no RegisterCustomManagedConfig method.", Kind);
                return false;
            }

            object externalObject = config;
            if (Kind == ConfigBackendKind.ConfigLib)
            {
                var flat = JunkDrawerConfigFlat.FromNested(config);
                _flat = flat;
                externalObject = flat;
            }

            method.Invoke(_system, new object?[]
            {
                JunkDrawerModSystem.ModId,
                externalObject,
                JunkDrawerModSystem.ConfigFileName,
                null,
                onSettingChanged,
                onConfigSaved
            });

            if (Kind == ConfigBackendKind.ConfigLib)
            {
                // ConfigLib does not assign parsed file values back onto a managed config object
                // (unlike ConfigKit); pull them through its AssignSettingsValues into our flat object.
                object? cfg = GetConfigObject();
                if (_flat != null)
                {
                    cfg?.GetType().GetMethod("AssignSettingsValues", new[] { typeof(object) })
                        ?.Invoke(cfg, new object[] { _flat });
                    config.CopyFrom(_flat.ToNested());
                }
            }
            return true;
        }
        catch (Exception e)
        {
            api.Logger.Warning("[JunkDrawer] Could not register config with {0}: {1}", Kind, e.InnerException?.Message ?? e.Message);
            return false;
        }
    }

    private object? GetConfigObject()
    {
        if (_system == null) return null;
        try
        {
            MethodInfo? getConfig = _system.GetType().GetMethod("GetConfig", new[] { typeof(string) });
            return getConfig?.Invoke(_system, new object[] { JunkDrawerModSystem.ModId });
        }
        catch
        {
            return null;
        }
    }

    private static object? GetSetting(object config, string code)
    {
        MethodInfo? getSetting = config.GetType().GetMethod("GetSetting", new[] { typeof(string) });
        if (getSetting == null) return null;

        foreach (var candidate in new[] { code, code.Replace('/', '.'), code.Replace('/', '-') })
        {
            try
            {
                var setting = getSetting.Invoke(config, new object[] { candidate });
                if (setting != null) return setting;
            }
            catch
            {
                // try next form
            }
        }
        return null;
    }

    private static bool SetSettingValue(object config, string code, object value)
    {
        var setting = GetSetting(config, code);
        if (setting == null) return false;
        try
        {
            PropertyInfo? valueProp = setting.GetType().GetProperty("Value");
            if (valueProp == null) return false;
            JToken token = value switch
            {
                bool b => new JValue(b),
                float f => new JValue(f),
                double d => new JValue((float)d),
                int i => new JValue(i),
                _ => new JValue(value.ToString())
            };
            valueProp.SetValue(setting, new JsonObject(token));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Copy settings changed by the external config manager back into our nested config.
    /// ConfigKit assigns JunkDrawerConfig directly; ConfigLib assigns our flat wrapper object.
    /// </summary>
    public void PullExternalInto(JunkDrawerConfig target)
    {
        if (Kind == ConfigBackendKind.ConfigLib && _flat != null)
            target.CopyFrom(_flat.ToNested());
    }

    /// <summary>Update the config manager's in-memory settings from our canonical config.</summary>
    public void ApplyValuesToExternal(JunkDrawerConfig config)
    {
        if (!IsExternal) return;
        object? cfg = GetConfigObject();
        if (cfg == null) return;

        if (Kind == ConfigBackendKind.ConfigLib)
        {
            _flat ??= JunkDrawerConfigFlat.FromNested(config);
            _flat.CopyFromNested(config);
            SetSettingValue(cfg, "TrashSlotsCount", config.TrashSlots.Count);
            SetSettingValue(cfg, "TrashSlotsPersistContents", config.TrashSlots.PersistContents);
            return;
        }

        SetSettingValue(cfg, "TrashSlots/Count", config.TrashSlots.Count);
        SetSettingValue(cfg, "TrashSlots/PersistContents", config.TrashSlots.PersistContents);
    }

    /// <summary>Update the config manager's settings from our canonical config and save its file.</summary>
    public void PushAndSave(JunkDrawerConfig config)
    {
        if (!IsExternal) return;
        object? cfg = GetConfigObject();
        if (cfg == null) return;

        ApplyValuesToExternal(config);
        try
        {
            cfg.GetType().GetMethod("WriteToFile")?.Invoke(cfg, null);
        }
        catch
        {
            // Config manager will report its own errors; values are still updated in memory.
        }
    }

    /// <summary>Reload from disk through the config manager, assigning values back onto our object.</summary>
    public bool Reload(JunkDrawerConfig target)
    {
        if (!IsExternal) return false;
        object? cfg = GetConfigObject();
        if (cfg == null) return false;
        try
        {
            var read = cfg.GetType().GetMethod("ReadFromFile", Type.EmptyTypes);
            read?.Invoke(cfg, null);
            var assign = cfg.GetType().GetMethod("AssignSettingsValues", new[] { typeof(object) });
            if (Kind == ConfigBackendKind.ConfigLib)
            {
                _flat ??= JunkDrawerConfigFlat.FromNested(target);
                assign?.Invoke(cfg, new object[] { _flat });
                target.CopyFrom(_flat.ToNested());
            }
            else
            {
                assign?.Invoke(cfg, new object[] { target });
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
