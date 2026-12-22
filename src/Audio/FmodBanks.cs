using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppFMODUnity;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Audio;

internal readonly record struct BankMemory(IntPtr Block, IntPtr Data, int Length);

internal static class FmodBanks
{
    private const string BundleFolder = "resources/audiobanks/";
    private const int Alignment = 32;
    private const int RiffMagic = 0x46464952;
    private const string MasterBank = "master";
    private const string StringsBank = "strings";

    private static readonly int ArrayHeaderBytes = IntPtr.Size * 4;
    private static readonly Dictionary<string, string> RegionBanks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AL"] = "alps",
        ["AU"] = "autumn",
        ["CA"] = "canyon",
        ["RO"] = "rockies",
        ["IS"] = "island",
    };
    private static readonly Dictionary<string, BankMemory?> Ready = new();
    private static readonly HashSet<string> InUse = new();
    private static readonly Dictionary<string, PendingBank> Pending = new();
    private static readonly List<string> Finished = new();

    private static Func<bool> _isEnabled = () => false;

    public static void Install(HarmonyLib.Harmony harmony, Func<bool> isEnabled)
    {
        _isEnabled = isEnabled;

        Type[] parameters = { typeof(TextAsset), typeof(bool) };
        MethodInfo loadBank = AccessTools.Method(typeof(RuntimeManager), nameof(RuntimeManager.LoadBank), parameters);

        GamePatches.Apply(harmony, typeof(FmodBanks), "Ghost sound bank hook",
            new GamePatch(loadBank, Postfix: nameof(AfterLoadBank)));
    }

    public static string ReadName(IntPtr bank) => FmodStudio.ReadBankPath(bank).Replace("bank:/", string.Empty);

    public static string? FindRegionBank(string mountainId) => RegionBanks.GetValueOrDefault(mountainId);

    public static bool IsReady(string name) => Ready.TryGetValue(name, out BankMemory? bank) && bank is not null;

    public static bool PrepareAll(string[] names)
    {
        var isReady = true;

        foreach (string name in names)
        {
            if (IsReady(name)) continue;

            Prepare(name);
            isReady = false;
        }

        return isReady;
    }

    public static void Prepare(string name)
    {
        if (Ready.ContainsKey(name) || Pending.ContainsKey(name)) return;

        string bundleName = BundleFolder + name.ToLowerInvariant();
        AssetBundle? bundle = Resources.FindObjectsOfTypeAll<AssetBundle>()
            .FirstOrDefault(loaded => loaded.name == bundleName);

        if (bundle != null)
        {
            Pending[name] = new PendingBank { Assets = bundle.LoadAllAssetsAsync<TextAsset>() };
            return;
        }

        string bundlePath = Path.Combine(Application.streamingAssetsPath, "AssetBundles", bundleName);
        Pending[name] = new PendingBank { Bundle = AssetBundle.LoadFromFileAsync(bundlePath) };
    }

    public static void Update()
    {
        if (Pending.Count == 0) return;

        Finished.Clear();

        foreach ((string name, PendingBank pending) in Pending)
        {
            if (!pending.TryFinish(out BankMemory? bank)) continue;

            Finished.Add(name);

            if (Ready.TryGetValue(name, out BankMemory? stored) && stored is not null)
            {
                if (bank is { } extra) Marshal.FreeHGlobal(extra.Block);

                continue;
            }

            Ready[name] = bank;
        }

        foreach (string name in Finished)
        {
            Pending.Remove(name);
        }
    }

    public static bool Load(IntPtr system, string name)
    {
        Prepare(name);
        if (Reserve(name) is not { } memory) return false;

        return LoadInto(system, memory) == FmodStudio.Ok;
    }

    public static BankMemory? Reserve(string name)
    {
        if (!Ready.TryGetValue(name, out BankMemory? bank) || bank is null) return null;

        InUse.Add(name);
        return bank;
    }

    public static int LoadInto(IntPtr system, BankMemory memory) => FmodStudio.LoadBankMemory(
        system, memory.Data, memory.Length, FmodStudio.LoadMemoryPoint, FmodStudio.LoadNonBlocking, out _);

    public static bool IsMaster(string name) =>
        name.Contains(MasterBank, StringComparison.OrdinalIgnoreCase)
        && !name.Contains(StringsBank, StringComparison.OrdinalIgnoreCase);

    public static void KeepOnly(IReadOnlyCollection<string> names)
    {
        var unused = Ready.Keys
            .Where(name => !InUse.Contains(name) && !names.Contains(name) && !IsMaster(name))
            .ToList();

        foreach (string name in unused)
        {
            if (Ready[name] is { } memory) Marshal.FreeHGlobal(memory.Block);

            Ready.Remove(name);
        }
    }

    private static void AfterLoadBank(TextAsset asset)
    {
        if (!_isEnabled()) return;

        try
        {
            IntPtr bank = FmodStudio.ListBanks(RuntimeManager.StudioSystem.handle)
                .FirstOrDefault(loaded => ReadName(loaded).Equals(asset.name, StringComparison.OrdinalIgnoreCase));
            if (bank == IntPtr.Zero) return;

            string name = ReadName(bank);
            if (name.Contains(StringsBank, StringComparison.OrdinalIgnoreCase) || Ready.ContainsKey(name)) return;

            Ready[name] = Copy(asset.bytes);
        }
        catch (Exception error)
        {
            Log.Failure("Ghost sound bank copy", error);
        }
    }

    private static unsafe BankMemory Copy(Il2CppStructArray<byte> bytes)
    {
        int length = bytes.Length;
        IntPtr block = Marshal.AllocHGlobal(length + Alignment);
        var data = new IntPtr((block.ToInt64() + Alignment - 1) & ~(long) (Alignment - 1));
        IntPtr start = bytes.Pointer + ArrayHeaderBytes;
        Buffer.MemoryCopy(start.ToPointer(), data.ToPointer(), length, length);
        if (length < 4 || Marshal.ReadInt32(data) != RiffMagic) Marshal.Copy(bytes.ToArray(), 0, data, length);

        return new BankMemory(block, data, length);
    }

    private sealed class PendingBank
    {
        private AssetBundle? _ownBundle;

        public AssetBundleCreateRequest? Bundle { get; set; }
        public AssetBundleRequest? Assets { get; set; }

        public bool TryFinish(out BankMemory? bank)
        {
            bank = null;

            if (Bundle is { isDone: true } bundleRequest)
            {
                Bundle = null;
                _ownBundle = bundleRequest.assetBundle;
                if (_ownBundle == null) return true;

                Assets = _ownBundle.LoadAllAssetsAsync<TextAsset>();
            }

            if (Assets is not { isDone: true } assetsRequest) return false;

            TextAsset? asset = assetsRequest.allAssets
                .Select(loaded => loaded.TryCast<TextAsset>())
                .FirstOrDefault(text => text != null);
            if (asset != null) bank = Copy(asset.bytes);

            if (_ownBundle != null) _ownBundle.Unload(true);

            return true;
        }
    }
}
