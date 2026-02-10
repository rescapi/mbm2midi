using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Common;

namespace Mbm2Midi;

/// <summary>
/// Builds a standard MIDI file from captured MBM simulation events.
/// </summary>
public class MidiBuilder
{
    private readonly MBMFile mbmFile;
    private readonly int updateHz;
    private readonly string chipSelection;
    private readonly bool verbose;

    // Track per-channel state for building MIDI events
    private readonly int[] currentNote = new int[MbmConstants.NumChannels];
    private readonly int[] currentGmProgram = new int[MbmConstants.NumChannels];
    private readonly int[] currentVolume = new int[MbmConstants.NumChannels];
    private readonly long[] cumulativePitchBend = new long[MbmConstants.NumChannels];

    public MidiBuilder(MBMFile mbmFile, int updateHz, string chipSelection, bool verbose)
    {
        this.mbmFile = mbmFile;
        this.updateHz = updateHz;
        this.chipSelection = chipSelection;
        this.verbose = verbose;
    }

    public MidiFile Build(IReadOnlyList<CapturedEvent> events)
    {
        var midiFile = new MidiFile();
        midiFile.TimeDivision = new TicksPerQuarterNoteTimeDivision((short)updateHz);

        // Initialize volumes to maximum (0 = loudest in MBM)
        Array.Fill(currentVolume, 0);
        Array.Fill(currentNote, 0);
        Array.Fill(currentGmProgram, -1);
        Array.Fill(cumulativePitchBend, 0L);

        // Track 0: tempo map + song name
        var tempoTrack = BuildTempoTrack(events);
        midiFile.Chunks.Add(tempoTrack);

        // Tracks 1-9: melodic channels
        for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
        {
            var track = BuildMelodicTrack(channel, events);
            midiFile.Chunks.Add(track);
        }

        // Track 10: drums
        var drumTrack = BuildDrumTrack(events);
        midiFile.Chunks.Add(drumTrack);

        return midiFile;
    }

    private TrackChunk BuildTempoTrack(IReadOnlyList<CapturedEvent> events)
    {
        var midiEvents = new List<MidiEvent>();

        // Song name
        if (!string.IsNullOrEmpty(mbmFile.Header.TrackName))
        {
            midiEvents.Add(new SequenceTrackNameEvent(mbmFile.Header.TrackName));
        }

        // Constant tempo: 1 quarter note = 1 second (60 BPM) with PPQ = updateHz.
        // MBM speed is already encoded in event spacing.
        const long microsPerQuarterNote = 1_000_000;
        var tempoEvent = new SetTempoEvent(microsPerQuarterNote);
        tempoEvent.DeltaTime = 0;
        midiEvents.Add(tempoEvent);

        return new TrackChunk(midiEvents.ToArray());
    }

    private TrackChunk BuildMelodicTrack(int channel, IReadOnlyList<CapturedEvent> events)
    {
        var midiEvents = new List<MidiEvent>();
        int midiChannel = channel; // MIDI channels 0-8 for MBM channels 0-8

        // Track name
        var nameEvent = new SequenceTrackNameEvent($"Channel {channel + 1}");
        midiEvents.Add(nameEvent);

        long lastTick = 0;
        int activeNote = -1;
        bool programSent = false;
        long channelPitchBend = 0;

        foreach (var captured in events)
        {
            if (captured.Channel != channel) continue;

            long delta = captured.Tick - lastTick;

            switch (captured.Type)
            {
                case CapturedEventType.InstrumentChangeAudio:
                case CapturedEventType.InstrumentChangeMusic:
                {
                    int gmProgram = GetGmProgram(captured);
                    if (gmProgram != currentGmProgram[channel] || !programSent)
                    {
                        currentGmProgram[channel] = gmProgram;
                        var pc = new ProgramChangeEvent((SevenBitNumber)(byte)gmProgram);
                        pc.Channel = (FourBitNumber)(byte)midiChannel;
                        pc.DeltaTime = delta;
                        midiEvents.Add(pc);
                        lastTick = captured.Tick;
                        delta = 0;
                        programSent = true;
                    }
                    break;
                }

                case CapturedEventType.NoteOn:
                {
                    int midiNote = MbmNoteToMidi(captured.Value1);
                    if (midiNote < 0 || midiNote > 127) break;

                    // Send program change if not yet sent
                    if (!programSent)
                    {
                        int gmProgram = GetDefaultGmProgram(channel);
                        currentGmProgram[channel] = gmProgram;
                        var pc = new ProgramChangeEvent((SevenBitNumber)(byte)gmProgram);
                        pc.Channel = (FourBitNumber)(byte)midiChannel;
                        pc.DeltaTime = delta;
                        midiEvents.Add(pc);
                        lastTick = captured.Tick;
                        delta = 0;
                        programSent = true;
                    }

                    // Reset pitch bend on new note
                    if (channelPitchBend != 0)
                    {
                        channelPitchBend = 0;
                        var resetPb = new PitchBendEvent((ushort)8192);
                        resetPb.Channel = (FourBitNumber)(byte)midiChannel;
                        resetPb.DeltaTime = delta;
                        midiEvents.Add(resetPb);
                        lastTick = captured.Tick;
                        delta = 0;
                    }

                    int velocity = MbmVolumeToVelocity(currentVolume[channel]);
                    var noteOn = new NoteOnEvent((SevenBitNumber)(byte)midiNote, (SevenBitNumber)(byte)velocity);
                    noteOn.Channel = (FourBitNumber)(byte)midiChannel;
                    noteOn.DeltaTime = delta;
                    midiEvents.Add(noteOn);
                    lastTick = captured.Tick;
                    activeNote = midiNote;
                    currentNote[channel] = captured.Value1;
                    break;
                }

                case CapturedEventType.NoteOff:
                {
                    if (activeNote >= 0)
                    {
                        var noteOff = new NoteOffEvent((SevenBitNumber)(byte)activeNote, SevenBitNumber.MinValue);
                        noteOff.Channel = (FourBitNumber)(byte)midiChannel;
                        noteOff.DeltaTime = delta;
                        midiEvents.Add(noteOff);
                        lastTick = captured.Tick;
                        activeNote = -1;
                    }
                    break;
                }

                case CapturedEventType.VolumeChange:
                {
                    currentVolume[channel] = captured.Value1;
                    int midiVolume = MbmVolumeToMidiCC(captured.Value1);
                    var volumeCC = new ControlChangeEvent((SevenBitNumber)7, (SevenBitNumber)(byte)midiVolume);
                    volumeCC.Channel = (FourBitNumber)(byte)midiChannel;
                    volumeCC.DeltaTime = delta;
                    midiEvents.Add(volumeCC);
                    lastTick = captured.Tick;
                    break;
                }

                case CapturedEventType.PitchBend:
                {
                    channelPitchBend += captured.Value1;
                    // Scale: MBM pitch bend value is in frequency units.
                    // A reasonable scale: ±12 semitones range, value typically -10..+10
                    // Map to MIDI pitch bend center (8192) with sensitivity
                    int midiPb = 8192 + (int)(channelPitchBend * 64);
                    midiPb = Math.Clamp(midiPb, 0, 16383);
                    var pbEvent = new PitchBendEvent((ushort)midiPb);
                    pbEvent.Channel = (FourBitNumber)(byte)midiChannel;
                    pbEvent.DeltaTime = delta;
                    midiEvents.Add(pbEvent);
                    lastTick = captured.Tick;
                    break;
                }

                case CapturedEventType.NoteLink:
                {
                    // Note link slides to a new note without re-triggering
                    int newMidiNote = MbmNoteToMidi(captured.Value1);
                    if (activeNote >= 0 && newMidiNote >= 0 && newMidiNote <= 127)
                    {
                        // Calculate pitch bend to reach new note from current active note
                        int semitoneOffset = newMidiNote - activeNote;
                        // MIDI pitch bend: ±2 semitones = 0..16383, center=8192
                        // With default ±2 semitone range: 1 semitone = 4096 units
                        int midiPb = 8192 + semitoneOffset * 4096;
                        midiPb = Math.Clamp(midiPb, 0, 16383);
                        var pbEvent = new PitchBendEvent((ushort)midiPb);
                        pbEvent.Channel = (FourBitNumber)(byte)midiChannel;
                        pbEvent.DeltaTime = delta;
                        midiEvents.Add(pbEvent);
                        lastTick = captured.Tick;
                        currentNote[channel] = captured.Value1;
                    }
                    break;
                }

                case CapturedEventType.Sustain:
                {
                    // Sustain: release note with sustain pedal effect
                    if (activeNote >= 0)
                    {
                        // Sustain pedal on
                        var sustainOn = new ControlChangeEvent((SevenBitNumber)64, (SevenBitNumber)127);
                        sustainOn.Channel = (FourBitNumber)(byte)midiChannel;
                        sustainOn.DeltaTime = delta;
                        midiEvents.Add(sustainOn);
                        delta = 0;

                        // Note off (sustain pedal will let it ring)
                        var noteOff = new NoteOffEvent((SevenBitNumber)(byte)activeNote, SevenBitNumber.MinValue);
                        noteOff.Channel = (FourBitNumber)(byte)midiChannel;
                        noteOff.DeltaTime = 0;
                        midiEvents.Add(noteOff);

                        // Sustain pedal off after a short delay (1 tick)
                        var sustainOff = new ControlChangeEvent((SevenBitNumber)64, SevenBitNumber.MinValue);
                        sustainOff.Channel = (FourBitNumber)(byte)midiChannel;
                        sustainOff.DeltaTime = 1;
                        midiEvents.Add(sustainOff);

                        lastTick = captured.Tick + 1;
                        activeNote = -1;
                    }
                    break;
                }
            }
        }

        // End any remaining note
        if (activeNote >= 0)
        {
            var noteOff = new NoteOffEvent((SevenBitNumber)(byte)activeNote, SevenBitNumber.MinValue);
            noteOff.Channel = (FourBitNumber)(byte)midiChannel;
            noteOff.DeltaTime = 0;
            midiEvents.Add(noteOff);
        }

        return new TrackChunk(midiEvents.ToArray());
    }

    private TrackChunk BuildDrumTrack(IReadOnlyList<CapturedEvent> events)
    {
        var midiEvents = new List<MidiEvent>();
        const int drumMidiChannel = 9;

        var nameEvent = new SequenceTrackNameEvent("Drums");
        midiEvents.Add(nameEvent);

        long lastTick = 0;
        // Track active drum notes to send note-offs
        var activeDrumNotes = new HashSet<int>();

        foreach (var captured in events)
        {
            long delta = captured.Tick - lastTick;

            if (captured.Type == CapturedEventType.DrumHit)
            {
                // Turn off any active drum notes first
                foreach (int note in activeDrumNotes)
                {
                    var noteOff = new NoteOffEvent((SevenBitNumber)(byte)note, SevenBitNumber.MinValue);
                    noteOff.Channel = (FourBitNumber)drumMidiChannel;
                    noteOff.DeltaTime = delta;
                    midiEvents.Add(noteOff);
                    lastTick = captured.Tick;
                    delta = 0;
                }
                activeDrumNotes.Clear();

                // FM drum bits
                int fmBits = captured.Value1;
                foreach (int gmNote in DrumMapper.MapFmDrumBits(fmBits))
                {
                    var noteOn = new NoteOnEvent((SevenBitNumber)(byte)gmNote, (SevenBitNumber)100);
                    noteOn.Channel = (FourBitNumber)drumMidiChannel;
                    noteOn.DeltaTime = delta;
                    midiEvents.Add(noteOn);
                    lastTick = captured.Tick;
                    delta = 0;
                    activeDrumNotes.Add(gmNote);
                }

                // PSG drum
                int psgDrum = captured.Value2;
                if (psgDrum > 0)
                {
                    int gmNote = DrumMapper.MapPsgDrum(psgDrum);
                    if (!activeDrumNotes.Contains(gmNote))
                    {
                        var noteOn = new NoteOnEvent((SevenBitNumber)(byte)gmNote, (SevenBitNumber)90);
                        noteOn.Channel = (FourBitNumber)drumMidiChannel;
                        noteOn.DeltaTime = delta;
                        midiEvents.Add(noteOn);
                        lastTick = captured.Tick;
                        delta = 0;
                        activeDrumNotes.Add(gmNote);
                    }
                }
            }
            else if (captured.Type == CapturedEventType.AdpcmHit)
            {
                int gmNote = DrumMapper.MapAdpcmSample(captured.Value1);
                // Turn off previous instance if active
                if (activeDrumNotes.Contains(gmNote))
                {
                    var noteOff = new NoteOffEvent((SevenBitNumber)(byte)gmNote, SevenBitNumber.MinValue);
                    noteOff.Channel = (FourBitNumber)drumMidiChannel;
                    noteOff.DeltaTime = delta;
                    midiEvents.Add(noteOff);
                    lastTick = captured.Tick;
                    delta = 0;
                }

                var noteOn = new NoteOnEvent((SevenBitNumber)(byte)gmNote, (SevenBitNumber)100);
                noteOn.Channel = (FourBitNumber)drumMidiChannel;
                noteOn.DeltaTime = delta;
                midiEvents.Add(noteOn);
                lastTick = captured.Tick;
                activeDrumNotes.Add(gmNote);
            }
        }

        // Turn off remaining drum notes
        foreach (int note in activeDrumNotes)
        {
            var noteOff = new NoteOffEvent((SevenBitNumber)(byte)note, SevenBitNumber.MinValue);
            noteOff.Channel = (FourBitNumber)drumMidiChannel;
            noteOff.DeltaTime = 0;
            midiEvents.Add(noteOff);
        }

        return new TrackChunk(midiEvents.ToArray());
    }

    private int GetGmProgram(CapturedEvent captured)
    {
        bool useAudio = ShouldUseAudioChip(captured.Channel);

        if (captured.Type == CapturedEventType.InstrumentChangeAudio && useAudio)
            return InstrumentMapper.MapAudioInstrument(mbmFile, captured.Value1);

        if (captured.Type == CapturedEventType.InstrumentChangeMusic && !useAudio)
            return InstrumentMapper.MapMusicInstrument(mbmFile, captured.Value1);

        // If the event type doesn't match the preferred chip, still map it
        if (captured.Type == CapturedEventType.InstrumentChangeAudio)
            return InstrumentMapper.MapAudioInstrument(mbmFile, captured.Value1);

        return InstrumentMapper.MapMusicInstrument(mbmFile, captured.Value1);
    }

    private int GetDefaultGmProgram(int channel)
    {
        bool useAudio = ShouldUseAudioChip(channel);
        if (useAudio)
            return InstrumentMapper.MapAudioInstrument(mbmFile, mbmFile.Header.StartInstrumentsAudio[channel]);
        return InstrumentMapper.MapMusicInstrument(mbmFile, mbmFile.Header.StartInstrumentsMusic[channel]);
    }

    private bool ShouldUseAudioChip(int channel)
    {
        if (chipSelection == "msx-audio") return true;
        if (chipSelection == "msx-music") return false;
        // Stereo: prefer based on header global chip mode
        return mbmFile.Header.GlobalChipMode switch
        {
            0 => true,  // MSX-Audio only
            1 => false, // MSX-Music only
            _ => true,  // Stereo/both -> prefer audio (OPL has richer patches)
        };
    }

    /// <summary>
    /// Converts MBM note (1-96) to MIDI note number.
    /// MBM note 1 (C in lowest octave) = MIDI 24 (C1)
    /// </summary>
    private static int MbmNoteToMidi(int mbmNote)
    {
        return mbmNote + 23;
    }

    /// <summary>
    /// Converts MBM volume (0=loudest, 62=silent) to MIDI velocity (0-127).
    /// </summary>
    private static int MbmVolumeToVelocity(int mbmVolume)
    {
        int velocity = (int)((62 - mbmVolume) * 127.0 / 62.0);
        return Math.Clamp(velocity, 1, 127);
    }

    /// <summary>
    /// Converts MBM volume (0=loudest, 62=silent) to MIDI CC#7 (0-127).
    /// </summary>
    private static int MbmVolumeToMidiCC(int mbmVolume)
    {
        int cc = (int)((62 - mbmVolume) * 127.0 / 62.0);
        return Math.Clamp(cc, 0, 127);
    }
}
