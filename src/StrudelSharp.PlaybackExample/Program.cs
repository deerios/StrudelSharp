using System.CommandLine;
using System.Globalization;
using StrudelSharp.Audio;
using StrudelSharp.PlaybackExample;

SoundBank.Default.AddPiano();

var songArgument = new Argument<string>("song")
{
    Description = "The song to play: " + string.Join("; ", Songs.All.Select(s => $"{s.Name} ({s.Description})")),
    DefaultValueFactory = _ => Songs.All[0].Name,
};
songArgument.AcceptOnlyFromAmong([.. Songs.All.Select(s => s.Name)]);

var secondsOption = new Option<double?>("--seconds")
{
    Description = "How long to play. By default, playback goes on until you stop it, and a file gets the whole song.",
    CustomParser = result =>
    {
        // a decimal point in every language
        if (double.TryParse(result.Tokens[0].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value is > 0 and < double.PositiveInfinity) return value;
        result.AddError("--seconds must be a number above 0.");
        return null;
    },
};

var wavOption = new Option<FileInfo?>("--wav") { Description = "Write a WAV file instead of playing." };
var deviceOption = new Option<string>("--device")
{
    Description = "The ALSA device to play on (Linux only).",
    DefaultValueFactory = _ => "default",
};

var command = new RootCommand("Plays songs written with StrudelSharp.") { songArgument, secondsOption, wavOption, deviceOption };
command.SetAction(async (arguments, cancellation) =>
{
    var song = Songs.All.Single(s => s.Name == arguments.GetValue(songArgument));
    double? seconds = arguments.GetValue(secondsOption);

    if (arguments.GetValue(wavOption) is { } file) Playback.WriteWav(song, file, seconds);
    else await Playback.PlayAsync(song, seconds, arguments.GetValue(deviceOption)!, cancellation);
});
return await command.Parse(args).InvokeAsync();
