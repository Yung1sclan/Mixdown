using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

partial class Desk
{
    AudioMixer mixer;
    string mixedOutput;
    readonly TextBlock outputName = Label("Playback output", 20, white, true);
    readonly TextBlock outputNote = Label("Reading Windows audio sessions…", 14, soft);
    readonly StackPanel channels = new();
    readonly StackPanel mixSlots = new() { Orientation = Orientation.Horizontal };
    int slotIndex;
    Button recallMix, saveMix, selectOutput;
    bool choosingOutput;
    string MixPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Interrupted", "Mixdown", "presets.json");

    record MixPreset(string Device, int Slot, Dictionary<string, AudioMixer.Level> Levels);
    List<MixPreset> mixPresets = new();
    static MixPreset CaptureMix(AudioMixer source, int slot) => new(source.Selected.Id, slot,
        source.Channels.Select((c, i) => (c, i)).ToDictionary(pair => pair.i == 0 ? "@output" : pair.c.Name, pair => pair.c.Current));
    MixPreset CurrentMix() => mixPresets.FirstOrDefault(p => p.Device == mixer?.Selected?.Id && p.Slot == slotIndex);

    static readonly ControlTemplate volumeTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
          <Grid Background="Transparent">
            <Track x:Name="PART_Track">
              <Track.DecreaseRepeatButton>
                <RepeatButton Command="Slider.DecreaseLarge">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton">
                      <Border Height="5" Background="#bcfa72" CornerRadius="3" Margin="0,0,-6,0"/>
                    </ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width="15" Height="15">
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Ellipse Fill="#bcfa72"/>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command="Slider.IncreaseLarge">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton">
                      <Border Height="5" Background="#484c4e" CornerRadius="3" Margin="-6,0,0,0"/>
                    </ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
        """);

    void Mixdown()
    {
        try
        {
            if (!testing && File.Exists(MixPath))
                mixPresets = JsonSerializer.Deserialize<List<MixPreset>>(File.ReadAllText(MixPath)) ?? new();
        }
        catch (Exception) { status.Text = "Could not load saved presets"; }
        selectOutput = Btn("Outputs", () => { choosingOutput = !choosingOutput; RefreshMix(true); });
        AddTop(Pair(Column(outputName, outputNote), Row(selectOutput, Btn("Routing ↗", () => Open("ms-settings:apps-volume")))));
        saveMix = Btn("Save", SaveMix);
        recallMix = Btn("Apply", ApplyMix, true);
        for (int i = 0; i < 3; i++)
        {
            int slot = i;
            var b = Btn((slot + 1).ToString(), () => { slotIndex = slot; UpdateMixSlots(); });
            b.Width = 40;
            mixSlots.Children.Add(b);
        }
        Bottom(status);
        Bottom(Pair(Row(Label("Preset   ", 16, white, true), mixSlots), Row(saveMix, recallMix)));
        Scroll(channels);
        RefreshMix(true);
        if (testing) return;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        poll.Tick += (_, _) =>
        {
            if (WindowState != WindowState.Minimized && Mouse.LeftButton == MouseButtonState.Released && !choosingOutput)
                RefreshMix();
        };
        poll.Start();
        Closed += (_, _) => { poll.Stop(); mixer?.Dispose(); };
    }
    void UpdateMixSlots()
    {
        var preset = CurrentMix();
        for (var i = 0; i < mixSlots.Children.Count; ++i)
        {
            var b = (Button)mixSlots.Children[i];
            b.Foreground = i == slotIndex ? lime : soft;
            b.FontFamily = i == slotIndex ? heading : FontFamily;
            b.ToolTip = $"Preset {i + 1}";
        }
        recallMix.IsEnabled = preset != null && !choosingOutput;
        saveMix.IsEnabled = mixer?.Selected != null && !choosingOutput;
        saveMix.Content = preset == null ? "Save" : "Update";
        status.Text = preset == null ? $"Preset {slotIndex + 1} is empty on this output" :
            $"Preset {slotIndex + 1}   ·   Includes master and {preset.Levels.Count - 1} app channels";
    }
    void RefreshMix(bool force = false)
    {
        var fresh = new AudioMixer();
        try
        {
            fresh.Read(mixedOutput);
            var old = mixer;
            bool redraw = force || old == null || fresh.Selected != old.Selected ||
                !fresh.Channels.Select(c => (c.Name, c.Current)).SequenceEqual(old.Channels.Select(c => (c.Name, c.Current)));
            mixer = fresh;
            old?.Dispose();
            if (!redraw) return;
            channels.Children.Clear();
            outputName.Text = fresh.Selected?.Name ?? "No active output";
            outputName.ToolTip = outputName.Text;
            outputNote.Text = choosingOutput ? "Choose the device to mix" :
                fresh.Selected == null ? "Connect a playback device" :
                (fresh.Selected.Default ? "Default output" : "Selected output") + $"    ·    {fresh.Outputs.Count} available";
            selectOutput.Content = choosingOutput ? "Back" : "Outputs";
            if (choosingOutput)
            {
                foreach (var device in fresh.Outputs.OrderByDescending(d => d.Default))
                {
                    var label = Label(device.Name, 16, white, true);
                    label.ToolTip = device.Name;
                    channels.Children.Add(Box(Pair(Column(label, Label(device.Default ? "Windows default" : "Playback device", 13, soft)),
                        Btn("Mix", () => { mixedOutput = device.Id; choosingOutput = false; RefreshMix(true); }, device == fresh.Selected)), 10));
                }
                channels.Children.Add(Btn("Follow Windows default", () => { mixedOutput = null; choosingOutput = false; RefreshMix(true); }));
            }
            else
            {
                for (int i = 0; i < fresh.Channels.Count; i++)
                {
                    if (i == 1) channels.Children.Add(new Border { Child = Label("Applications", 17, soft, true), Margin = new Thickness(0, 3, 0, 9) });
                    channels.Children.Add(ChannelRow(i));
                }
                if (fresh.Channels.Count == 1) channels.Children.Add(Label("Play audio in an app to show its controls.", 15, soft));
            }
            UpdateMixSlots();
        }
        catch (Exception ex)
        {
            if (fresh != mixer) fresh.Dispose();
            mixer?.Dispose(); mixer = null;
            channels.Children.Clear();
            outputName.Text = "Audio unavailable";
            outputNote.Text = ex.Message;
            UpdateMixSlots();
            status.Text = "Waiting for Windows audio";
        }
    }
    Border ChannelRow(int index)
    {
        var channel = mixer.Channels[index];
        bool muted = channel.Current.Muted;
        var text = Label(channel.Name, 16, white, true);
        text.ToolTip = channel.Name;
        text.Width = 148;
        var percent = Label($"{channel.Current.Volume:P0}", 15, white);
        percent.Width = 64;
        percent.TextAlignment = TextAlignment.Center;
        var slider = new Slider
        {
            Template = volumeTemplate, IsMoveToPointEnabled = true, Cursor = Cursors.Hand,
            Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5, Height = 34,
            Value = Math.Round(channel.Current.Volume * 100), IsSnapToTickEnabled = true
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, channel.Name + " volume");
        slider.ValueChanged += (_, _) =>
        {
            try
            {
                mixer.Channels[index].SetVolume((float)slider.Value / 100);
                percent.Text = $"{slider.Value:0}%";
            }
            catch (Exception e) { status.Text = e.Message; }
        };
        var mute = Btn(muted ? "Unmute" : "Mute", () =>
        {
            try { mixer.Channels[index].SetMute(!muted); RefreshMix(true); }
            catch (Exception e) { status.Text = e.Message; }
        });
        mute.Width = 88;
        mute.Foreground = muted ? lime : white;
        var layout = new DockPanel();
        DockPanel.SetDock(text, Dock.Left);
        layout.Children.Add(text);
        var buttons = Row(percent, mute);
        DockPanel.SetDock(buttons, Dock.Right);
        layout.Children.Add(buttons);
        layout.Children.Add(slider);
        return Box(layout, 11, index == 0 ? lime : edge);
    }
    void SaveMix()
    {
        RefreshMix(true);
        if (mixer?.Selected == null) return;
        try
        {
            var preset = CaptureMix(mixer, slotIndex);
            var updated = mixPresets.Where(p => p.Slot != slotIndex || p.Device != preset.Device).Append(preset).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(MixPath));
            File.WriteAllText(MixPath + ".tmp", JsonSerializer.Serialize(updated));
            File.Move(MixPath + ".tmp", MixPath, true);
            mixPresets = updated;
            UpdateMixSlots();
            status.Text = $"Saved preset {slotIndex + 1} on this output";
        }
        catch (Exception e) { status.Text = e.Message; }
    }
    void ApplyMix()
    {
        var preset = CurrentMix();
        if (preset == null) return;
        try
        {
            for (int i = mixer.Channels.Count - 1; i >= 0; i--)
            {
                var c = mixer.Channels[i];
                if (preset.Levels.TryGetValue(i == 0 ? "@output" : c.Name, out var level)) c.Apply(level);
            }
            RefreshMix(true);
            status.Text = $"Applied preset {slotIndex + 1} to matching channels";
        }
        catch (Exception e) { status.Text = e.Message; }
    }
    async Task TestMixdown(Action<bool, string> check)
    {
        await Task.Yield();
        check(mixer != null && mixer.Channels.Count > 0, "Live Windows output discovered");
        check(mixer.Channels.All(c => c.Current.Volume >= 0 && c.Current.Volume <= 1),
            $"Read {mixer.Outputs.Count} devices and {mixer.Channels.Count} channels");
        var saved = CaptureMix(mixer, 0);
        var restored = JsonSerializer.Deserialize<MixPreset>(JsonSerializer.Serialize(saved));
        check(restored.Levels["@output"] == saved.Levels["@output"], "Preset serialisation round trip");
        float sample = -1; bool muted = false;
        new AudioMixer.Channel("Test", null, v => sample = v, m => muted = m).Apply(new AudioMixer.Level(1.25f, true));
        check(sample == 1 && muted, "Simulated volume clamping and mute");
        choosingOutput = true; RefreshMix(true);
        check(channels.Children.Count == mixer.Outputs.Count + 1, "Output picker populated");
        choosingOutput = false; RefreshMix(true);
        check(channels.Children.Count >= mixer.Channels.Count, "Mixer controls rendered read-only");
    }
}
