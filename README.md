# Quiet Mixer

A Windows x64 headphone mixer with six presets, an eight-band equalizer and adjustable Step focus. It processes the game's playback audio and sends the result to your headset.

## Set up a new PC

Download **QuietMixer-Windows-x64.zip** from [Releases](https://github.com/BANNEDSNIPER/QuietMixer/releases/latest). Choose **Extract All** and open **QuietMixer**. No separate .NET installation is needed.

1. If VB-CABLE is missing, extract the included `VBCABLE_Driver_Pack46.zip`. Read the license, run `VBCABLE_Setup_x64.exe` as administrator, install the driver and restart Windows.
2. Set the game's audio device to **CABLE Input (VB-Audio Virtual Cable)**. Leave the Windows default output on your headset.
3. Open `QuietMixer.exe`. Choose the same **CABLE Input** under **Game output** and your physical headset under **Headphones**. Click **Start playback**.

The bundle starts on **Footsteps** with Step focus at 100%, headphone level at 70% and a 50 ms buffer. Step focus looks for an impact and scuff close together. It can also respond to similar sounds. The same adjustment goes to both channels to preserve stereo cues. At 0% the preset keeps its EQ alone.

See [START HERE](QuietMixer/START%20HERE.txt) for routing and troubleshooting. The original [VB-CABLE](https://www.vb-cable.com) driver ZIP is included separately under its own terms. It is donationware by Vincent Burel. Donations are welcome.

## Themes and updates

Use the Theme picker to switch between six palettes. Use Check for update to look for the latest GitHub release, then Update to replace the current executable and restart in the same folder. Quiet Mixer keeps its existing settings and leaves VB-CABLE installed.

## Quiet Peaks

Select **Quiet Peaks** to reduce sudden loud peaks. It cuts the loudest frequency bands immediately and returns gain quickly once the sound falls below the threshold. The game sends one combined mix, so sounds in the same band can be reduced together.

## Adaptive Footsteps

Open **AI**, download the 1 KB model and select **Footsteps** with Step focus above zero. The model uses six spectral features to adjust EQ during playback. Audio stays on your PC. The weights were trained on synthetic mixtures, so results vary with the game mix. You can turn the model off from the AI tab.

## Build from source

With the .NET 10 SDK on Windows, run the following from the repository root.

```powershell
dotnet publish src/QuietMixer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o QuietMixer
Start-Process -FilePath .\QuietMixer\QuietMixer.exe -ArgumentList '--eq-test', 'eq-results.txt' -Wait -WorkingDirectory $PWD
Get-Content eq-results.txt
Compress-Archive -Path QuietMixer -DestinationPath QuietMixer-Windows-x64.zip
```

Package a clean checkout before launching the interface. Running the app stores local device IDs beside the executable. See [Notices](QuietMixer/Notices) for runtime and dependency licenses.
