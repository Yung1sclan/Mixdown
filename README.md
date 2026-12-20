# Mixdown

Control per-app volume and save mixes for each Windows audio output.

## Build and run

Use Windows 10 (2004 or newer) or Windows 11, the .NET 8 SDK and PowerShell 7. Run `./build.ps1` from the repository root.

Open `Apps\Mixdown\Mixdown.exe`. Keep the files in its folder together. To add desktop and Start menu shortcuts run `./install.ps1`. Run `./install.ps1 -Remove` before moving the folder.

## Using Mixdown

Select Outputs to choose the playback device to mix. Routing opens Windows' per-app routing settings. The master and application controls change live levels. Multiple sessions for one process name share a control. Pick a numbered slot and click Save to store the current mix for this output. Apply restores matching channels, including the master. Each output has three slots.

## Testing

Run `./test.ps1` after building. Generated test files stay under Tests.

[All apps](https://github.com/Yung1sclan/Apps) · [HK Grotesk license](HKGrotesk-OFL.txt) · [Inter license](Inter-LICENSE.txt)
