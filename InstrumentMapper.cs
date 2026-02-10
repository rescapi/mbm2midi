namespace Mbm2Midi;

/// <summary>
/// Maps MBM instrument indices to General MIDI program numbers.
/// Handles both OPLL ROM presets (MSX-Music) and OPL voice patches (MSX-Audio).
/// </summary>
public static class InstrumentMapper
{
    /// <summary>
    /// OPLL ROM preset (1-15) -> GM program number (0-127)
    /// </summary>
    private static readonly int[] OpllToGm = new int[]
    {
        0,   // 0: Custom -> Acoustic Grand Piano (fallback)
        40,  // 1: Violin
        24,  // 2: Guitar (Nylon)
        0,   // 3: Piano (Acoustic Grand)
        73,  // 4: Flute
        71,  // 5: Clarinet
        68,  // 6: Oboe
        56,  // 7: Trumpet
        19,  // 8: Organ (Church Organ)
        60,  // 9: Horn (French Horn)
        80,  // 10: Synthesizer (Square Lead)
        6,   // 11: Harpsichord
        11,  // 12: Vibraphone
        38,  // 13: Synth Bass
        32,  // 14: Acoustic Bass
        27,  // 15: Electric Guitar (Clean)
    };

    /// <summary>
    /// Maps an MBM instrument index to a GM program number using MSX-Music (OPLL) data.
    /// </summary>
    public static int MapMusicInstrument(MBMFile mbmFile, int instrumentIndex)
    {
        if (instrumentIndex < 1 || instrumentIndex > 16)
            return 0;

        int opllPreset = mbmFile.Header.InstrumentListMusic[instrumentIndex - 1].Instrument;
        if (opllPreset >= 0 && opllPreset < OpllToGm.Length)
            return OpllToGm[opllPreset];

        return 0; // Custom instrument -> piano
    }

    /// <summary>
    /// Maps an MBM instrument index to a GM program number using MSX-Audio (OPL) voice data.
    /// Matches the 9-byte patch against known presets and categorizes by name.
    /// </summary>
    public static int MapAudioInstrument(MBMFile mbmFile, int instrumentIndex)
    {
        if (instrumentIndex < 1 || instrumentIndex > 16)
            return 80;

        // Extract the 9-byte voice data for this instrument
        byte[] voiceData = new byte[9];
        for (int byteIndex = 0; byteIndex < 9; byteIndex++)
            voiceData[byteIndex] = mbmFile.Header.VoiceDataAudio[instrumentIndex - 1, byteIndex];

        // Try to match against known presets
        string? name = MbmConstants.LookupAudioVoiceName(voiceData);
        if (name == null)
            return 80; // Fallback: Lead Synth

        return MapOplNameToGm(name);
    }

    /// <summary>
    /// Maps an OPL preset name to a GM program number based on instrument category.
    /// </summary>
    private static int MapOplNameToGm(string name)
    {
        string lower = name.ToLowerInvariant();

        // Bass family -> GM 32-39
        if (lower.Contains("bass"))
        {
            if (lower.Contains("synth")) return 38;      // Synth Bass 1
            if (lower.Contains("electric")) return 33;    // Electric Bass (finger)
            if (lower.Contains("slap")) return 36;        // Slap Bass 1
            if (lower.Contains("rock")) return 34;        // Electric Bass (pick)
            return 32;                                     // Acoustic Bass
        }

        // Strings
        if (lower.Contains("string") || lower.Contains("violin") || lower.Contains("synth violin"))
        {
            if (lower.Contains("synth")) return 50;       // Synth Strings 1
            if (lower.Contains("violin")) return 40;      // Violin
            return 48;                                     // String Ensemble 1
        }

        if (lower.Contains("harp") && !lower.Contains("harpsichord"))
        {
            if (lower.Contains("mouth")) return 22;       // Harmonica
            if (lower.Contains("laser")) return 80;       // Square Lead
            return 46;                                     // Orchestral Harp
        }

        // Brass
        if (lower.Contains("trumpet"))
        {
            if (lower.Contains("synth")) return 62;       // Synth Brass 1
            return 56;                                     // Trumpet
        }
        if (lower.Contains("trombone")) return 57;        // Trombone
        if (lower.Contains("tuba")) return 58;            // Tuba
        if (lower.Contains("brass"))
        {
            if (lower.Contains("bell")) return 14;        // Tubular Bells
            return 61;                                     // Brass Section
        }

        // Woodwinds
        if (lower.Contains("saxophone")) return 65;       // Alto Sax
        if (lower.Contains("clarinet")) return 71;        // Clarinet
        if (lower.Contains("oboe")) return 68;            // Oboe
        if (lower.Contains("horn")) return 60;            // French Horn
        if (lower.Contains("flute"))
        {
            if (lower.Contains("synth")) return 75;       // Pan Flute
            return 73;                                     // Flute
        }
        if (lower.Contains("piccolo")) return 72;         // Piccolo

        // Piano family
        if (lower.Contains("piano"))
        {
            if (lower.Contains("electric")) return 4;     // Electric Piano 1
            if (lower.Contains("dx-7")) return 5;         // Electric Piano 2
            if (lower.Contains("synth") || lower.Contains("space") || lower.Contains("acid")) return 4;
            return 0;                                      // Acoustic Grand Piano
        }

        // Organ family
        if (lower.Contains("organ"))
        {
            if (lower.Contains("pipe")) return 19;        // Church Organ
            if (lower.Contains("electric")) return 16;    // Drawbar Organ
            if (lower.Contains("funk")) return 18;        // Rock Organ
            return 16;                                     // Drawbar Organ
        }
        if (lower.Contains("accordion")) return 21;       // Accordion
        if (lower.Contains("harmonica")) return 22;       // Harmonica

        // Guitar family
        if (lower.Contains("guitar"))
        {
            if (lower.Contains("spanish")) return 24;     // Nylon Guitar
            if (lower.Contains("fuzz") || lower.Contains("rock") || lower.Contains("hardrock")) return 29; // Overdriven Guitar
            if (lower.Contains("blues")) return 25;       // Steel Guitar
            if (lower.Contains("slide")) return 26;       // Jazz Guitar
            if (lower.Contains("funny")) return 27;       // Clean Guitar
            return 25;                                     // Steel Guitar
        }
        if (lower.Contains("banjo")) return 105;          // Banjo
        if (lower.Contains("koto")) return 107;           // Koto
        if (lower.Contains("sitar")) return 104;          // Sitar
        if (lower.Contains("plucked")) return 45;         // Pizzicato Strings

        // Synth family
        if (lower.Contains("synth"))
        {
            if (lower.Contains("lead")) return 80;        // Square Lead
            if (lower.Contains("sweep")) return 95;       // Pad 8 (sweep)
            if (lower.Contains("heavy")) return 81;       // Saw Lead
            return 80;                                     // Square Lead
        }

        // Percussion/mallet
        if (lower.Contains("marimba")) return 12;         // Marimba
        if (lower.Contains("xylophone")) return 13;       // Xylophone
        if (lower.Contains("vibraphone")) return 11;      // Vibraphone
        if (lower.Contains("bell"))
        {
            if (lower.Contains("percussion")) return 112; // Tinkle Bell
            return 14;                                     // Tubular Bells
        }
        if (lower.Contains("chimes")) return 14;          // Tubular Bells
        if (lower.Contains("celeste")) return 8;          // Celesta
        if (lower.Contains("santool")) return 15;         // Dulcimer

        // Harpsichord / Clavichord
        if (lower.Contains("harpsichord")) return 6;      // Harpsichord
        if (lower.Contains("clavicode")) return 7;        // Clavinet

        // Drums/percussion mapped as instruments
        if (lower.Contains("drum"))
        {
            if (lower.Contains("steel")) return 114;      // Steel Drums
            if (lower.Contains("snare")) return 115;      // Woodblock (closest)
            return 117;                                    // Melodic Tom
        }
        if (lower.Contains("hihat")) return 115;          // Woodblock

        // Misc/SFX
        if (lower.Contains("warmth")) return 89;          // Pad 2 (warm)
        if (lower.Contains("chord")) return 89;           // Pad 2 (warm)
        if (lower.Contains("new wave")) return 81;        // Saw Lead
        if (lower.Contains("psg")) return 80;             // Square Lead
        if (lower.Contains("electron")) return 82;        // Calliope Lead
        if (lower.Contains("comic")) return 124;          // Telephone Ring
        if (lower.Contains("alien") || lower.Contains("invasion") || lower.Contains("sonic")) return 102; // Echo Drops
        if (lower.Contains("wanderer")) return 88;        // Pad 1 (new age)

        // Default fallback
        return 80; // Square Lead
    }

    /// <summary>
    /// Gets a human-readable name for a GM program number.
    /// </summary>
    public static string GetGmProgramName(int program)
    {
        return program switch
        {
            0 => "Acoustic Grand Piano",
            4 => "Electric Piano 1",
            5 => "Electric Piano 2",
            6 => "Harpsichord",
            7 => "Clavinet",
            8 => "Celesta",
            11 => "Vibraphone",
            12 => "Marimba",
            13 => "Xylophone",
            14 => "Tubular Bells",
            15 => "Dulcimer",
            16 => "Drawbar Organ",
            18 => "Rock Organ",
            19 => "Church Organ",
            21 => "Accordion",
            22 => "Harmonica",
            24 => "Nylon Guitar",
            25 => "Steel Guitar",
            26 => "Jazz Guitar",
            27 => "Clean Guitar",
            29 => "Overdriven Guitar",
            32 => "Acoustic Bass",
            33 => "Electric Bass (finger)",
            34 => "Electric Bass (pick)",
            36 => "Slap Bass 1",
            38 => "Synth Bass 1",
            40 => "Violin",
            45 => "Pizzicato Strings",
            46 => "Orchestral Harp",
            48 => "String Ensemble 1",
            50 => "Synth Strings 1",
            56 => "Trumpet",
            57 => "Trombone",
            58 => "Tuba",
            60 => "French Horn",
            61 => "Brass Section",
            62 => "Synth Brass 1",
            65 => "Alto Sax",
            68 => "Oboe",
            71 => "Clarinet",
            72 => "Piccolo",
            73 => "Flute",
            75 => "Pan Flute",
            80 => "Square Lead",
            81 => "Saw Lead",
            82 => "Calliope Lead",
            88 => "Pad 1 (new age)",
            89 => "Pad 2 (warm)",
            95 => "Pad 8 (sweep)",
            102 => "Echo Drops",
            104 => "Sitar",
            105 => "Banjo",
            107 => "Koto",
            114 => "Steel Drums",
            _ => $"GM {program}",
        };
    }
}
