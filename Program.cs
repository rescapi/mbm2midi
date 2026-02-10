namespace Mbm2Midi;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h") || args.Contains("/?"))
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        string inputPath = "";
        string outputPath = "";
        int hz = 60;
        string chipSelection = "stereo";
        bool verbose = false;

        int index = 0;
        while (index < args.Length)
        {
            string arg = args[index];
            switch (arg)
            {
                case "-o" or "--output":
                    if (index + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --output"); return 1; }
                    outputPath = args[++index];
                    break;
                case "--hz":
                    if (index + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --hz"); return 1; }
                    if (!int.TryParse(args[++index], out hz) || (hz != 50 && hz != 60))
                    {
                        Console.Error.WriteLine("--hz must be 50 or 60");
                        return 1;
                    }
                    break;
                case "--chip-mode":
                    if (index + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --chip-mode"); return 1; }
                    chipSelection = args[++index].ToLowerInvariant() switch
                    {
                        "audio" => "msx-audio",
                        "music" => "msx-music",
                        "both" => "stereo",
                        "auto" => "stereo",
                        var other => other
                    };
                    if (chipSelection != "msx-audio" && chipSelection != "msx-music" && chipSelection != "stereo")
                    {
                        Console.Error.WriteLine("--chip-mode must be audio, music, both, or auto");
                        return 1;
                    }
                    break;
                case "--chip":
                    if (index + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --chip"); return 1; }
                    chipSelection = args[++index].ToLowerInvariant();
                    if (chipSelection != "msx-audio" && chipSelection != "msx-music" && chipSelection != "stereo")
                    {
                        Console.Error.WriteLine("--chip must be msx-audio, msx-music, or stereo");
                        return 1;
                    }
                    break;
                case "-v" or "--verbose":
                    verbose = true;
                    break;
                default:
                    if (arg.StartsWith("-"))
                    {
                        Console.Error.WriteLine($"Unknown option: {arg}");
                        return 1;
                    }
                    inputPath = arg;
                    break;
            }
            index++;
        }

        if (string.IsNullOrEmpty(inputPath))
        {
            Console.Error.WriteLine("No input file specified.");
            return 1;
        }

        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine($"File not found: {inputPath}");
            return 1;
        }

        if (string.IsNullOrEmpty(outputPath))
        {
            outputPath = Path.ChangeExtension(inputPath, ".mid");
        }

        try
        {
            var converter = new MbmToMidiConverter
            {
                InputPath = inputPath,
                OutputPath = outputPath,
                UpdateHz = hz,
                ChipSelection = chipSelection,
                Verbose = verbose,
            };
            converter.Convert();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            if (verbose) Console.Error.WriteLine(exception.StackTrace);
            return 1;
        }
    }

    static void PrintUsage()
    {
        Console.WriteLine("mbm2midi - Convert MoonBlaster 1.4 MBM files to Standard MIDI");
        Console.WriteLine();
        Console.WriteLine("Usage: mbm2midi <input.mbm> [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  -o, --output <file>     Output MIDI file (default: input with .mid extension)");
        Console.WriteLine("  --hz <50|60>            Playback rate (default: 60)");
        Console.WriteLine("  --chip <mode>           Chips to include: msx-audio, msx-music, stereo (default: stereo)");
        Console.WriteLine("  --chip-mode <mode>      Deprecated. Use --chip instead (audio, music, both, auto)");
        Console.WriteLine("  -v, --verbose           Show detailed conversion info");
        Console.WriteLine("  -h, --help, /?          Show this help");
    }
}
