using System.Runtime.InteropServices;
using System.Text;
using LmdTogether.Network;

namespace LmdTogether.Audio;

[StructLayout(LayoutKind.Sequential)]
internal struct FmodVector
{
    public float X;
    public float Y;
    public float Z;

    public FmodVector(UnityEngine.Vector3 value)
    {
        X = value.x;
        Y = value.y;
        Z = value.z;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct FmodAttributes
{
    public FmodVector Position;
    public FmodVector Velocity;
    public FmodVector Forward;
    public FmodVector Up;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FmodParameterDescription
{
    public IntPtr Name;
    public ulong Id;
    public float Minimum;
    public float Maximum;
    public float DefaultValue;
    public int Type;
    public uint Flags;
    public Guid Guid;
}

internal static class FmodStudio
{
    public const uint Version = 0x00020111;
    public const int Ok = 0;
    public const int LoadMemoryPoint = 1;
    public const uint LoadNonBlocking = 0x1;
    public const int StopAllowFadeout = 0;

    private const uint FixedParameterFlags = 0x1 | 0x2 | 0x4;

    private const string Library = "fmodstudio";

    private static readonly IntPtr[] SingleInstance = new IntPtr[1];
    private static readonly Dictionary<Guid, EventParameters> KnownParameters = new();
    private static readonly EventParameters NoParameters =
        new(Array.Empty<ulong>(), Array.Empty<byte>());

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_Create")]
    public static extern int CreateSystem(out IntPtr system, uint headerVersion);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_Initialize")]
    public static extern int Initialize(
        IntPtr system,
        int maxChannels,
        uint studioFlags,
        uint flags,
        IntPtr extraDriverData);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_Update")]
    public static extern int Update(IntPtr system);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_FlushCommands")]
    public static extern int FlushCommands(IntPtr system);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_Release")]
    public static extern int Release(IntPtr system);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_LoadBankMemory")]
    public static extern int LoadBankMemory(
        IntPtr system,
        IntPtr buffer,
        int length,
        int mode,
        uint flags,
        out IntPtr bank);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetListenerAttributes")]
    public static extern int GetListenerAttributes(
        IntPtr system,
        int listener,
        out FmodAttributes attributes,
        IntPtr attenuationPosition);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_SetListenerAttributes")]
    public static extern int SetListenerAttributes(
        IntPtr system,
        int listener,
        ref FmodAttributes attributes,
        IntPtr attenuationPosition);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetBusByID")]
    public static extern int GetBusById(IntPtr system, ref Guid id, out IntPtr bus);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetVCAByID")]
    public static extern int GetVcaById(IntPtr system, ref Guid id, out IntPtr vca);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bus_GetID")]
    public static extern int GetBusId(IntPtr bus, out Guid id);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bus_GetVolume")]
    public static extern int GetBusVolume(IntPtr bus, out float volume, out float finalVolume);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bus_SetVolume")]
    public static extern int SetBusVolume(IntPtr bus, float volume);

    [DllImport(Library, EntryPoint = "FMOD_Studio_VCA_GetID")]
    public static extern int GetVcaId(IntPtr vca, out Guid id);

    [DllImport(Library, EntryPoint = "FMOD_Studio_VCA_GetVolume")]
    public static extern int GetVcaVolume(IntPtr vca, out float volume, out float finalVolume);

    [DllImport(Library, EntryPoint = "FMOD_Studio_VCA_SetVolume")]
    public static extern int SetVcaVolume(IntPtr vca, float volume);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetID")]
    public static extern int GetEventId(IntPtr description, out Guid id);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_IsSnapshot")]
    public static extern int IsSnapshot(IntPtr description, out bool isSnapshot);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_GetPlaybackState")]
    public static extern int GetPlaybackState(IntPtr instance, out int state);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_GetParameterByName")]
    public static extern int GetParameterByName(
        IntPtr instance,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        out float value,
        out float finalValue);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_Stop")]
    public static extern int Stop(IntPtr instance, int mode);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_GetDescription")]
    public static extern int GetDescription(IntPtr instance, out IntPtr description);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_Release")]
    public static extern int ReleaseInstance(IntPtr instance);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_Start")]
    public static extern int Start(IntPtr instance);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_Get3DAttributes")]
    public static extern int Get3DAttributes(IntPtr instance, out FmodAttributes attributes);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_Set3DAttributes")]
    public static extern int Set3DAttributes(IntPtr instance, ref FmodAttributes attributes);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_SetParameterByName")]
    public static extern int SetParameterByName(
        IntPtr instance,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        float value,
        bool ignoreSeekSpeed);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_SetVolume")]
    public static extern int SetVolume(IntPtr instance, float volume);

    public static string ReadEventPath(IntPtr description) => ReadPath(description, GetEventPath);

    public static string ReadBankPath(IntPtr bank) => ReadPath(bank, GetBankPath);

    public static IntPtr[] ListBanks(IntPtr system) => ReadList(system, GetBankCount, GetBankList);

    public static IntPtr[] ListBuses(IntPtr bank) => ReadList(bank, GetBusCount, GetBusList);

    public static IntPtr[] ListVcas(IntPtr bank) => ReadList(bank, GetVcaCount, GetVcaList);

    public static IntPtr[] ListEvents(IntPtr bank) => ReadList(bank, GetEventCount, GetEventList);

    public static bool TryCreateInstance(IntPtr system, Guid eventId, out IntPtr instance)
    {
        instance = IntPtr.Zero;
        return GetEventById(system, ref eventId, out IntPtr description) == Ok
            && CreateInstance(description, out instance) == Ok;
    }

    public static int CopyInstances(IntPtr description, ref IntPtr[] buffer) =>
        CopyList(description, ref buffer, GetInstanceCount, GetInstanceList);

    public static int CopyBanks(IntPtr system, ref IntPtr[] buffer) =>
        CopyList(system, ref buffer, GetBankCount, GetBankList);

    public static IntPtr FindFirstInstance(IntPtr description) =>
        GetInstanceList(description, SingleInstance, 1, out int count) == Ok && count > 0
            ? SingleInstance[0]
            : IntPtr.Zero;

    public static SoundParameter[] ListParameters(IntPtr instance)
    {
        Span<SoundParameter> values = stackalloc SoundParameter[SoundParameter.MaxCount];
        int count = ReadParameters(instance, values);
        return count == 0 ? Array.Empty<SoundParameter>() : values[..count].ToArray();
    }

    public static int ReadParameters(IntPtr instance, Span<SoundParameter> values)
    {
        EventParameters known = ParametersOf(instance);
        var count = 0;

        foreach (byte index in known.Sent)
        {
            if (GetParameterById(instance, known.Ids[index], out float value, out _) == Ok)
            {
                values[count++] = new SoundParameter(index, value);
            }
        }

        return count;
    }

    public static ulong[] ReadParameterIds(IntPtr instance) => ParametersOf(instance).Ids;

    public static void SetParameters(IntPtr instance, ReadOnlySpan<SoundParameter> parameters, bool ignoreSeekSpeed)
    {
        if (parameters.Length > 0) SetParameters(instance, ReadParameterIds(instance), parameters, ignoreSeekSpeed);
    }

    public static void SetParameters(
        IntPtr instance,
        ulong[] ids,
        ReadOnlySpan<SoundParameter> parameters,
        bool ignoreSeekSpeed)
    {
        foreach (SoundParameter parameter in parameters)
        {
            if (parameter.Index >= ids.Length) continue;

            SetParameterById(instance, ids[parameter.Index], parameter.Value, ignoreSeekSpeed);
        }
    }

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetEventByID")]
    private static extern int GetEventById(IntPtr system, ref Guid id, out IntPtr description);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetBankCount")]
    private static extern int GetBankCount(IntPtr system, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_System_GetBankList")]
    private static extern int GetBankList(IntPtr system, IntPtr[] banks, int capacity, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetBusCount")]
    private static extern int GetBusCount(IntPtr bank, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetBusList")]
    private static extern int GetBusList(IntPtr bank, IntPtr[] buses, int capacity, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetVCACount")]
    private static extern int GetVcaCount(IntPtr bank, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetVCAList")]
    private static extern int GetVcaList(IntPtr bank, IntPtr[] vcas, int capacity, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetPath")]
    private static extern int GetBankPath(IntPtr bank, byte[] path, int size, out int retrieved);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetEventCount")]
    private static extern int GetEventCount(IntPtr bank, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_Bank_GetEventList")]
    private static extern int GetEventList(IntPtr bank, IntPtr[] events, int capacity, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetPath")]
    private static extern int GetEventPath(IntPtr description, byte[] path, int size, out int retrieved);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetInstanceCount")]
    private static extern int GetInstanceCount(IntPtr description, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetInstanceList")]
    private static extern int GetInstanceList(IntPtr description, IntPtr[] instances, int capacity, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_CreateInstance")]
    private static extern int CreateInstance(IntPtr description, out IntPtr instance);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetParameterDescriptionCount")]
    private static extern int GetParameterCount(IntPtr description, out int count);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventDescription_GetParameterDescriptionByIndex")]
    private static extern int GetParameterByIndex(
        IntPtr description,
        int index,
        out FmodParameterDescription parameter);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_GetParameterByID")]
    private static extern int GetParameterById(IntPtr instance, ulong id, out float value, out float finalValue);

    [DllImport(Library, EntryPoint = "FMOD_Studio_EventInstance_SetParameterByID")]
    private static extern int SetParameterById(IntPtr instance, ulong id, float value, bool ignoreSeekSpeed);

    private static string ReadPath(IntPtr owner, PathReader readPath)
    {
        byte[] buffer = new byte[256];
        return readPath(owner, buffer, buffer.Length, out int length) == Ok && length > 0
            ? Encoding.UTF8.GetString(buffer, 0, length - 1)
            : string.Empty;
    }

    private static IntPtr[] ReadList(IntPtr owner, CountReader readCount, ListReader readList)
    {
        if (readCount(owner, out int count) != Ok || count == 0) return Array.Empty<IntPtr>();

        var items = new IntPtr[count];
        if (readList(owner, items, count, out int read) != Ok) return Array.Empty<IntPtr>();

        return read == count ? items : items[..read];
    }

    private static int CopyList(IntPtr owner, ref IntPtr[] buffer, CountReader readCount, ListReader readList)
    {
        if (readCount(owner, out int count) != Ok || count == 0) return 0;

        if (buffer.Length < count) buffer = new IntPtr[count];
        return readList(owner, buffer, buffer.Length, out count) == Ok ? count : 0;
    }

    private static EventParameters ParametersOf(IntPtr instance)
    {
        if (GetDescription(instance, out IntPtr description) != Ok || GetEventId(description, out Guid eventId) != Ok)
        {
            return NoParameters;
        }

        if (KnownParameters.TryGetValue(eventId, out EventParameters? known)) return known;

        if (GetParameterCount(description, out int count) != Ok) return NoParameters;

        var ids = new ulong[count];
        var sent = new List<byte>();

        for (var index = 0; index < count; index++)
        {
            if (GetParameterByIndex(description, index, out FmodParameterDescription parameter) != Ok) continue;

            ids[index] = parameter.Id;
            bool isSent = index <= byte.MaxValue
                && sent.Count < SoundParameter.MaxCount
                && (parameter.Flags & FixedParameterFlags) == 0;
            if (isSent) sent.Add((byte) index);
        }

        return KnownParameters[eventId] = new EventParameters(ids, sent.ToArray());
    }

    private sealed record EventParameters(ulong[] Ids, byte[] Sent);

    private delegate int PathReader(IntPtr owner, byte[] path, int size, out int retrieved);

    private delegate int CountReader(IntPtr owner, out int count);

    private delegate int ListReader(IntPtr owner, IntPtr[] items, int capacity, out int count);
}
