using MelonLoader;
using MelonLoader.Preferences;
using UnityEngine;

namespace LmdTogether.Config;

internal sealed class TogetherSettings
{
    private const string FilePath = "UserData/LMD-Together.cfg";

    private static readonly ValueRange<double> VolumeRange = new(0.0, 1.0);

    private readonly MelonPreferences_Category _category = MelonPreferences.CreateCategory("LMD-Together");

    private bool _isChanged;

    public TogetherSettings()
    {
        _category.SetFilePath(FilePath);
        Load();
        _category.SaveToFile(false);

        foreach (MelonPreferences_Entry entry in _category.Entries)
        {
            entry.OnEntryValueChangedUntyped.Subscribe((_, _) => _isChanged = true);
        }
    }

    public bool IsEnabled { get; private set; }
    public bool ShowNameTags { get; private set; }
    public bool ShowStandings { get; private set; }
    public bool ShowNotifications { get; private set; }
    public bool PlayGhostSounds { get; private set; }
    public float GhostSoundVolume { get; private set; }
    public bool ShowGhostParticles { get; private set; }
    public bool ShowGhostBlood { get; private set; }
    public bool ShowGhostRagdolls { get; private set; }
    public bool KeepRidingWhilePaused { get; private set; }
    public KeyCode LobbyWindowKey { get; private set; }
    public KeyCode LobbyWindowControllerKey { get; private set; }
    public KeyCode ReadyKey { get; private set; }
    public KeyCode ReadyControllerKey { get; private set; }
    public KeyCode ChatKey { get; private set; }
    public KeyCode ChatControllerKey { get; private set; }
    public KeyCode KickLeftKey { get; private set; }
    public KeyCode KickLeftControllerKey { get; private set; }
    public KeyCode KickRightKey { get; private set; }
    public KeyCode KickRightControllerKey { get; private set; }
    public KeyCode BananaKey { get; private set; }
    public KeyCode BananaControllerKey { get; private set; }
    public LobbyRules Rules { get; private set; }

    public void ReloadIfChanged()
    {
        if (!_isChanged) return;

        _isChanged = false;
        Load();
    }

    public void SetRules(LobbyRules rules)
    {
        Write("RuleKickOffBike", rules.KickOffBike);
        Write("RuleKickCooldownSeconds", rules.KickCooldownSeconds);
        Write("RuleBananas", rules.Bananas);
        Write("RuleBananaCooldownSeconds", rules.BananaCooldownSeconds);
        Write("RuleBananaLimit", rules.BananaLimit);
        _category.SaveToFile(false);

        Rules = rules;
    }

    private void Load()
    {
        IsEnabled = Read("Enabled", true);
        ShowNameTags = Read("ShowNameTags", false);
        ShowStandings = Read("ShowStandings", true);
        ShowNotifications = Read("ShowNotifications", true);
        PlayGhostSounds = Read("PlayGhostSounds", true);
        GhostSoundVolume = Mathf.Clamp01((float) Read("GhostSoundVolume", 1.0, validator: VolumeRange));
        ShowGhostParticles = Read("ShowGhostParticles", true);
        ShowGhostBlood = Read("ShowGhostBlood", true);
        ShowGhostRagdolls = Read("ShowGhostRagdolls", true);
        KeepRidingWhilePaused = Read("KeepRidingWhilePaused", true);

        LobbyWindowKey = Read("LobbyWindowKey", KeyCode.Tab);
        LobbyWindowControllerKey = Read("LobbyWindowControllerKey", KeyCode.JoystickButton7);
        ReadyKey = Read("ReadyKey", KeyCode.R);
        ReadyControllerKey = Read("ReadyControllerKey", KeyCode.JoystickButton3);
        ChatKey = Read("ChatKey", KeyCode.T);
        ChatControllerKey = Read("ChatControllerKey", KeyCode.JoystickButton6);
        KickLeftKey = Read("KickLeftKey", KeyCode.Q);
        KickLeftControllerKey = Read("KickLeftControllerKey", KeyCode.JoystickButton8);
        KickRightKey = Read("KickRightKey", KeyCode.E);
        KickRightControllerKey = Read("KickRightControllerKey", KeyCode.JoystickButton9);
        BananaKey = Read("BananaKey", KeyCode.B);
        BananaControllerKey = Read("BananaControllerKey", KeyCode.JoystickButton2);

        Rules = new LobbyRules(
            Read("RuleKickOffBike", false, isHidden: true),
            LobbyRules.Cooldowns.Clamp(Read("RuleKickCooldownSeconds", 0, isHidden: true)),
            Read("RuleBananas", false, isHidden: true),
            LobbyRules.Cooldowns.Clamp(Read("RuleBananaCooldownSeconds", 0, isHidden: true)),
            LobbyRules.BananaLimits.Clamp(Read("RuleBananaLimit", LobbyRules.NoLimit, isHidden: true)));
    }

    private void Write<T>(string name, T value) =>
        (_category.GetEntry<T>(name) ?? _category.CreateEntry(name, value)).Value = value;

    private T Read<T>(string name, T defaultValue, bool isHidden = false, ValueValidator? validator = null) =>
        (_category.GetEntry<T>(name) ??
         _category.CreateEntry(name, defaultValue, is_hidden: isHidden, validator: validator)).Value;
}
