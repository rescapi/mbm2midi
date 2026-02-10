using System.IO;
using System.Text;

namespace Mbm2Midi;

/// <summary>
/// Represents an instrument with volume for MSX-MUSIC channels
/// </summary>
public struct InstrumentDataMusic
{
    public byte Instrument;
    public byte Volume;
}

/// <summary>
/// MBM file header structure (based on MoonBlaster 1.4 format)
/// </summary>
public class MBMHeader
{
    public byte SongLength;
    public ushort Id;
    public byte[,] VoiceDataAudio = new byte[16, 9];  // 16 instruments, 9 bytes each
    public byte[] InstrumentListAudio = new byte[16];
    public InstrumentDataMusic[] InstrumentListMusic = new InstrumentDataMusic[16];
    public byte[] ChannelChipSet = new byte[10];
    public byte StartTempo;
    public byte Sustain;
    public string TrackName = "";
    public byte[] StartInstrumentsAudio = new byte[9];
    public byte[] StartInstrumentsMusic = new byte[9];
    public byte[,] OriginalInstrumentData = new byte[6, 8];
    public byte[] OriginalInstrumentProg = new byte[6];
    public string SampleKitName = "";
    public byte[] DrumSetupMusicPsg = new byte[15];
    public byte[] DrumVolumesMusic = new byte[3];
    public ushort[,] DrumFrequenciesMusic = new ushort[3, 3];
    public byte[] StartReverb = new byte[9];
    public byte LoopPosition;
    public byte GlobalChipMode;  // xchip: 0=MSX-AUDIO, 1=MSX-MUSIC, 2=STEREO

    public bool IsDrumMode => (Sustain & 0x20) != 0;
}

/// <summary>
/// Parses MBM (MoonBlaster 1.4) music files
/// </summary>
public class MBMFile
{
    public MBMHeader Header { get; } = new();
    public byte[] PositionTable { get; private set; } = Array.Empty<byte>();
    public ushort[] PatternAddresses { get; private set; } = Array.Empty<ushort>();
    public byte[] PatternData { get; private set; } = Array.Empty<byte>();
    public bool IsEditMode { get; private set; }

    private byte[] _rawData = Array.Empty<byte>();
    private int _patternDataOffset;

    public static MBMFile Load(string filename)
    {
        var mbm = new MBMFile();
        mbm.LoadFromFile(filename);
        return mbm;
    }

    private void LoadFromFile(string filename)
    {
        _rawData = File.ReadAllBytes(filename);
        using var ms = new MemoryStream(_rawData);
        using var reader = new BinaryReader(ms);

        // Read first byte - if 0xFF, it's EDIT mode
        byte firstByte = reader.ReadByte();
        IsEditMode = firstByte == 0xFF;

        if (IsEditMode)
        {
            // In EDIT mode: byte 0 = 0xFF marker, byte 1 = song length
            Header.SongLength = reader.ReadByte();
        }
        else
        {
            // In USER mode: byte 0 = song length
            Header.SongLength = firstByte;
        }

        // Read header ID
        Header.Id = reader.ReadUInt16();

        // Voice data for MSX-AUDIO (16 instruments × 9 bytes)
        for (int i = 0; i < 16; i++)
            for (int j = 0; j < 9; j++)
                Header.VoiceDataAudio[i, j] = reader.ReadByte();

        // Instrument list MSX-AUDIO
        for (int i = 0; i < 16; i++)
            Header.InstrumentListAudio[i] = reader.ReadByte();

        // Instrument/Volume list MSX-MUSIC
        for (int i = 0; i < 16; i++)
        {
            Header.InstrumentListMusic[i].Instrument = reader.ReadByte();
            Header.InstrumentListMusic[i].Volume = reader.ReadByte();
        }

        // Channel chip set
        for (int i = 0; i < 10; i++)
            Header.ChannelChipSet[i] = reader.ReadByte();

        // Start tempo
        Header.StartTempo = reader.ReadByte();

        // Sustain byte
        Header.Sustain = reader.ReadByte();

        // Track name (40 bytes = xnaam) + chip mode (1 byte = xchip)
        byte[] trackNameBytes = reader.ReadBytes(40);
        Header.TrackName = Encoding.ASCII.GetString(trackNameBytes).TrimEnd('\0', ' ');
        Header.GlobalChipMode = reader.ReadByte();

        // Start instruments MSX-AUDIO
        for (int i = 0; i < 9; i++)
            Header.StartInstrumentsAudio[i] = reader.ReadByte();

        // Start instruments MSX-MUSIC
        for (int i = 0; i < 9; i++)
            Header.StartInstrumentsMusic[i] = reader.ReadByte();

        // Original instrument data (6 × 8)
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 8; j++)
                Header.OriginalInstrumentData[i, j] = reader.ReadByte();

        // Original instrument program numbers
        for (int i = 0; i < 6; i++)
            Header.OriginalInstrumentProg[i] = reader.ReadByte();

        // Sample kit name (8 bytes)
        byte[] sampleKitBytes = reader.ReadBytes(8);
        Header.SampleKitName = Encoding.ASCII.GetString(sampleKitBytes).TrimEnd('\0', ' ');

        // Drum setup MSX-MUSIC/PSG
        for (int i = 0; i < 15; i++)
            Header.DrumSetupMusicPsg[i] = reader.ReadByte();

        // Drum volumes MSX-MUSIC
        for (int i = 0; i < 3; i++)
            Header.DrumVolumesMusic[i] = reader.ReadByte();

        // Drum frequencies MSX-MUSIC
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                Header.DrumFrequenciesMusic[i, j] = reader.ReadUInt16();

        // Skip 2 dummy bytes
        reader.ReadBytes(2);

        // Start reverb (detune)
        for (int i = 0; i < 9; i++)
            Header.StartReverb[i] = reader.ReadByte();

        // Loop position
        Header.LoopPosition = reader.ReadByte();

        // Calculate header size
        int headerSize = (int)ms.Position;

        // Read position table
        int positionTableLength = IsEditMode ? 201 : Header.SongLength + 1;
        PositionTable = reader.ReadBytes(positionTableLength);

        // Find highest pattern number to determine table size
        int highestPattern = 0;
        for (int i = 0; i < PositionTable.Length && i <= Header.SongLength; i++)
        {
            if (PositionTable[i] > highestPattern)
                highestPattern = PositionTable[i];
        }

        // Read pattern addresses (2 bytes each)
        PatternAddresses = new ushort[highestPattern];
        for (int i = 0; i < highestPattern; i++)
        {
            PatternAddresses[i] = reader.ReadUInt16();
        }

        // Store pattern data offset for later use
        _patternDataOffset = (int)ms.Position;

        // Read remaining data as pattern data
        PatternData = reader.ReadBytes((int)(ms.Length - ms.Position));
    }

    /// <summary>
    /// Gets raw pattern data starting at a position-based offset
    /// </summary>
    public ReadOnlySpan<byte> GetPatternDataForPosition(int position)
    {
        if (position < 0 || position >= PositionTable.Length)
            return ReadOnlySpan<byte>.Empty;

        int patternNum = PositionTable[position];
        if (patternNum < 1 || patternNum > PatternAddresses.Length)
            return ReadOnlySpan<byte>.Empty;

        int fileOffset = PatternAddresses[patternNum - 1];

        if (fileOffset >= 0 && fileOffset < _rawData.Length)
            return new ReadOnlySpan<byte>(_rawData, fileOffset, _rawData.Length - fileOffset);

        return ReadOnlySpan<byte>.Empty;
    }
}
