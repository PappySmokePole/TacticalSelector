using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace TacticalSelector;

[BepInPlugin(Guid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.pappysmokepole.tacticalselector";
    public const string Name = "PappySmokePole-TacticalSelector";
    public const string Version = "2.0.1";

    internal static new ManualLogSource Log;
    internal static Plugin Instance;

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<KeyCode> MenuKey;
    internal static ConfigEntry<float> HoldTime;
    internal static ConfigEntry<int> MinDevices;
    internal static ConfigEntry<float> MouseGain;
    internal static ConfigEntry<float> Deadzone;
    internal static ConfigEntry<float> MenuScale;
    internal static ConfigEntry<bool> DebugLogging;

    public override void Load()
    {
        Log = base.Log;
        Instance = this;

        Enabled = Config.Bind("1. General", "Enabled", true,
            "Hold the tactical key to pick one device. A short tap keeps the vanilla toggle-all behavior.");
        MenuKey = Config.Bind("1. General", "Tactical Key", KeyCode.T,
            "Must match your in-game 'Tactical device' key binding. If they differ the mod stays out of the way.");
        HoldTime = Config.Bind("1. General", "Hold Time", 0.25f,
            new ConfigDescription("Seconds the key must be held before the selector opens. Shorter = vanilla tap.",
                new AcceptableValueRange<float>(0.1f, 1f)));
        MinDevices = Config.Bind("1. General", "Minimum Devices", 2,
            new ConfigDescription("Only open the selector when the weapon has at least this many devices. With fewer, T works like vanilla.",
                new AcceptableValueRange<int>(1, 6)));
        MouseGain = Config.Bind("2. Menu", "Mouse Sensitivity", 12f,
            new ConfigDescription("How fast the mouse moves the selector cursor.",
                new AcceptableValueRange<float>(1f, 60f)));
        Deadzone = Config.Bind("2. Menu", "Center Deadzone", 0.3f,
            new ConfigDescription("Fraction of the ring radius treated as 'nothing selected'. Releasing in the center cancels.",
                new AcceptableValueRange<float>(0f, 0.8f)));
        MenuScale = Config.Bind("2. Menu", "Menu Scale", 1f,
            new ConfigDescription("Size of the selector.", new AcceptableValueRange<float>(0.5f, 2f)));
        DebugLogging = Config.Bind("3. Debug", "Debug Logging", false, "Log selector actions to LogOutput.log.");

        // Update/OnGUI live on a separate component that is only enabled while the
        // key is held or the menu is open, so the mod costs nothing per frame otherwise.
        Selector.Runner = AddComponent<SelectorRunner>();
        Selector.Runner.enabled = false;

        RepairIconCacheOnce();

        new TranslateCommandPatch().Enable();
        new TranslateAxesPatch().Enable();
        Log.LogInfo($"{Name} {Version} loaded");
    }

    /// <summary>
    /// 2.0.0 asked the game for 2x device icons. The game caches icons by item only (not by
    /// size) and saves them to its icon cache folder, so lights/lasers the selector had shown
    /// were drawn too big in the stash from then on. Clear that cache once, the same way the
    /// game does, so every icon is rendered again at its normal size. A marker file makes sure
    /// this only ever happens on the first start with 2.0.1 or later.
    /// </summary>
    private static void RepairIconCacheOnce()
    {
        string marker = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, Guid + ".iconcache-repaired");
        if (System.IO.File.Exists(marker)) return;
        try
        {
            if (Comfort.Common.Singleton<ItemIconCreator>.Instantiated)
                Comfort.Common.Singleton<ItemIconCreator>.Instance.ClearMemoryCache();
            ItemIconCache.ClearIconCache();
            System.IO.File.WriteAllText(marker, "Icon cache cleared once by " + Name + " " + Version + " (fixes oversized stash icons from 2.0.0).");
            Log.LogInfo("Cleared the game's item icon cache once (fixes oversized light/laser icons left by 2.0.0)");
        }
        catch (Exception e)
        {
            Log.LogWarning($"Could not clear the item icon cache: {e.Message}");
        }
    }
}

/// <summary>Per-frame driver. Disabled (no Update/OnGUI calls) while the selector is idle.</summary>
public sealed class SelectorRunner : MonoBehaviour
{
    public SelectorRunner(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        try { Selector.Update(); }
        catch (Exception e)
        {
            Plugin.Log.LogError(e);
            Selector.Reset();
        }
    }

    private void OnGUI()
    {
        try { Selector.Draw(); }
        catch (Exception e)
        {
            Plugin.Log.LogError(e);
            Selector.Reset();
        }
    }
}

/// <summary>Intercepts the tactical-device key press for the local player.</summary>
internal sealed class TranslateCommandPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FirearmHandsInputTranslator), nameof(FirearmHandsInputTranslator.TranslateCommand));

    [PatchPrefix]
    private static bool Prefix(FirearmHandsInputTranslator __instance, ECommand command,
        ref InputNode.ETranslateResult __result)
    {
        // Cheapest checks first: almost every command is irrelevant while the selector is idle.
        if (Selector.Bypass) return true;
        bool idle = !Selector.IsMenuOpen && !Selector.IsPending;
        if (idle && command != ECommand.ToggleTacticalDevice) return true;
        Player player = __instance._player;
        if (player == null || !player.IsYourPlayer) return true;

        if (Selector.IsMenuOpen)
        {
            // Mouse buttons are used by the menu; don't fire or aim while it's up.
            if (command == ECommand.ToggleShooting || command == ECommand.ToggleAlternativeShooting ||
                command == ECommand.ToggleTacticalDevice || command == ECommand.NextTacticalDevice)
            {
                __result = InputNode.ETranslateResult.Ignore;
                return false;
            }
            return true;
        }

        if (command != ECommand.ToggleTacticalDevice) return true;
        if (Selector.IsPending)
        {
            __result = InputNode.ETranslateResult.Ignore;
            return false;
        }
        if (!Plugin.Enabled.Value) return true;
        // Hold-to-use mode in game settings: leave vanilla alone.
        if (!__instance.IsPressTacticalInteraction) return true;
        // Key bound to something other than our configured key: leave vanilla alone.
        if (!Input.GetKey(Plugin.MenuKey.Value)) return true;

        Il2CppReferenceArray<LightsState> states = __instance.GetCurrentLightStates();
        if (states == null || states.Length < Plugin.MinDevices.Value) return true;

        Selector.BeginPending(__instance);
        __result = InputNode.ETranslateResult.Ignore;
        return false;
    }

}

/// <summary>Freezes camera look while the selector is open; the mouse drives the selector instead.</summary>
internal sealed class TranslateAxesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(MoveInputTranslator), nameof(MoveInputTranslator.TranslateAxes));

    [PatchPrefix]
    private static void Prefix(MoveInputTranslator __instance, ref Il2CppStructArray<float> axes)
    {
        if (!Selector.IsMenuOpen || axes == null) return;
        Player p = __instance._controller;
        if (p == null || !p.IsYourPlayer) return;
        for (int i = 2; i <= 5 && i < axes.Length; i++) axes[i] = 0f;
    }
}

internal sealed class DeviceEntry
{
    public string Id;
    public string Name;
    public bool IsActive;
    public int Mode;
    public int ModesCount;
    public string TypeLabel;
    public Item Item;
    public LightComponent Light;
}

internal static class Selector
{
    private enum State { Idle, Pending, Open }

    private static State _state = State.Idle;
    private static FirearmHandsInputTranslator _translator;
    private static float _pressTime;
    private static Vector2 _cursor; // pixels, y up
    private static int _hovered = -1;
    private static bool _clickedThisSession;
    private static readonly List<DeviceEntry> _devices = new List<DeviceEntry>();
    private static string _weaponLabel = "";

    internal static SelectorRunner Runner;
    internal static bool Bypass;
    internal static bool IsPending => _state == State.Pending;
    internal static bool IsMenuOpen => _state == State.Open;

    private static float Scale => Plugin.MenuScale.Value * Mathf.Max(0.6f, Screen.height / 1080f);
    private static float Radius => 150f * Scale;

    internal static void Reset()
    {
        _state = State.Idle;
        _translator = null;
        _hovered = -1;
        _devices.Clear();
        _weaponLabel = "";
        if (Runner != null) Runner.enabled = false;
    }

    internal static void BeginPending(FirearmHandsInputTranslator translator)
    {
        _translator = translator;
        _pressTime = Time.unscaledTime;
        _state = State.Pending;
        if (Runner != null) Runner.enabled = true;
    }

    private static bool TranslatorValid()
    {
        if (_translator == null) return false;
        Player p = _translator._player;
        if (p == null || !p.HealthController.IsAlive) return false;
        // wrappers differ between calls, so compare the game objects behind them
        IFirearmHandsController current = _translator._controller;
        if (current == null || p.HandsController == null || p.HandsController.Pointer != ((Il2CppObjectBase)current).Pointer) return false;
        return _translator._controller?.Item != null;
    }

    internal static void Update()
    {
        if (_state == State.Idle) return;
        if (!TranslatorValid())
        {
            Reset();
            return;
        }

        bool held = Input.GetKey(Plugin.MenuKey.Value);

        if (_state == State.Pending)
        {
            if (!held)
            {
                // Short tap: run the vanilla toggle-all.
                FirearmHandsInputTranslator t = _translator;
                Reset();
                Bypass = true;
                try { t.TranslateCommand(ECommand.ToggleTacticalDevice); }
                finally { Bypass = false; }
                if (Plugin.DebugLogging.Value) Debug("tap -> vanilla toggle");
                return;
            }
            if (Time.unscaledTime - _pressTime >= Plugin.HoldTime.Value)
            {
                RefreshDevices();
                if (_devices.Count == 0) { Reset(); return; }
                _cursor = Vector2.zero;
                _hovered = -1;
                _clickedThisSession = false;
                _state = State.Open;
                Ui.OnOpen();
                if (Plugin.DebugLogging.Value) Debug($"menu open, {_devices.Count} devices");
            }
            return;
        }

        // Open: the device list was built when the menu opened. Each frame only re-read
        // on/off and mode from the cached components (no allocations, no LINQ, no localization).
        SyncDevices();

        float gain = Plugin.MouseGain.Value;
        _cursor += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * gain;
        if (_cursor.magnitude > Radius) _cursor = _cursor.normalized * Radius;
        _hovered = HoveredIndex();

        if (Input.GetMouseButtonDown(0) && _hovered >= 0)
        {
            ApplyToggle(_hovered);
            _clickedThisSession = true;
        }
        if (Input.GetMouseButtonDown(1) && _hovered >= 0)
        {
            ApplyNextMode(_hovered);
        }

        if (!held)
        {
            if (_hovered >= 0 && !_clickedThisSession) ApplyToggle(_hovered);
            Reset();
        }
    }

    // Card i sits at angle StartAngle - i*step (clockwise). Two devices = left/right.
    internal static float StartAngle(int n) => n == 2 ? 180f : 90f;

    internal static float CardAngle(int i, int n) => StartAngle(n) - i * (360f / n);

    private static int HoveredIndex()
    {
        int n = _devices.Count;
        if (n == 0) return -1;
        if (_cursor.magnitude < Radius * Plugin.Deadzone.Value) return -1;
        if (n == 1) return 0;
        float ang = Mathf.Atan2(_cursor.y, _cursor.x) * Mathf.Rad2Deg;
        float step = 360f / n;
        float fromStart = Mathf.Repeat(StartAngle(n) - ang, 360f);
        return Mathf.RoundToInt(fromStart / step) % n;
    }

    internal static IReadOnlyList<DeviceEntry> Devices => _devices;
    internal static int Hovered => _hovered;
    internal static Vector2 Cursor => _cursor;
    internal static float RingRadius => Radius;
    internal static float UiScale => Scale;
    /// <summary>Weapon short name, upper-cased once when the menu opens.</summary>
    internal static string WeaponLabel => _weaponLabel;

    private static void RefreshDevices()
    {
        _devices.Clear();
        Weapon weapon = _translator._controller.Item;
        try { _weaponLabel = (weapon.ShortName.Localized() ?? "").ToUpperInvariant(); }
        catch { _weaponLabel = ""; }
        foreach (Slot slot in weapon.AllSlots)
        {
            LightComponent lc = slot?.ContainedItem?.GetItemComponent<LightComponent>();
            if (lc?.Item == null) continue;
            string name;
            try { name = lc.Item.ShortName.Localized(); }
            catch { name = lc.Item.TemplateId.ToString(); }
            _devices.Add(new DeviceEntry
            {
                Id = lc.Item.Id,
                Name = name,
                IsActive = lc.IsActive,
                Mode = lc.SelectedMode,
                ModesCount = lc._template?.ModesCount ?? 1,
                TypeLabel = TypeLabelFor(lc.Item),
                Item = lc.Item,
                Light = lc,
            });
        }
    }

    private static void SyncDevices()
    {
        for (int i = 0; i < _devices.Count; i++)
        {
            DeviceEntry d = _devices[i];
            if (d.Light == null) continue;
            d.IsActive = d.Light.IsActive;
            d.Mode = d.Light.SelectedMode;
        }
    }

    private static string TypeLabelFor(Item item)
    {
        if (item is TacticalCombo) return "TACTICAL DEVICE";
        if (item is LightLaser) return "LASER";
        if (item is Flashlight) return "FLASHLIGHT";
        return "DEVICE";
    }

    private static void ApplyToggle(int index)
    {
        DeviceEntry d = _devices[index];
        Apply(d.Id, toggle: true, nextMode: false);
        if (Plugin.DebugLogging.Value) Debug($"toggle {d.Name} -> {!d.IsActive}");
    }

    private static void ApplyNextMode(int index)
    {
        DeviceEntry d = _devices[index];
        if (d.ModesCount <= 1) return;
        Apply(d.Id, toggle: false, nextMode: true);
        if (Plugin.DebugLogging.Value) Debug($"mode {d.Name} -> {(d.Mode + 1) % d.ModesCount}");
    }

    private static void Apply(string id, bool toggle, bool nextMode)
    {
        Il2CppReferenceArray<LightsState> states = _translator.GetCurrentLightStates();
        if (states == null) return;
        for (int i = 0; i < states.Length; i++)
        {
            LightsState state = states[i];
            if (state.Id != id) continue;
            if (toggle) state.IsActive = !state.IsActive;
            if (nextMode) state.LightMode++;
            states[i] = state; // a game struct: the array hands out copies, so store it back
        }
        _translator._controller.SetLightsState(states, force: false, animated: true);
    }

    // Callers check Plugin.DebugLogging first so the message string is never built when logging is off.
    private static void Debug(string msg) => Plugin.Log.LogInfo(msg);

    internal static void Draw()
    {
        if (_state != State.Open || _devices.Count == 0) return;
        if (Event.current.type != EventType.Repaint) return;
        Ui.Draw();
    }
}
