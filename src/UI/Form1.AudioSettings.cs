namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox voiceSourceInput = null!;
    private Label voiceSourceHint = null!;

    private VoiceAudioSource SelectedVoiceSource =>
        voiceSourceInput.SelectedItem as VoiceAudioSource ?? VoiceAudioSource.Choices[0];

    private void InitializeAudioSourceSettings()
    {
        voiceSourceInput = new DarkComboBox
        {
            Name = "voiceSourceInput", AccessibleName = "Voice source",
            Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList,
            DropDownWidth = 340,
        };
        voiceSourceInput.Items.AddRange(VoiceAudioSource.Choices);
        voiceSourceInput.SelectedIndex = 0;
        voiceSourceHint = new Label
        {
            AutoSize = true, Dock = DockStyle.Top, ForeColor = AppTheme.Muted,
            Margin = new Padding(0, 4, 0, 8),
        };
        settingsLayout.SizeChanged += (_, _) =>
            voiceSourceHint.MaximumSize = new Size(Math.Max(120, settingsLayout.ClientSize.Width - 8), 0);
        voiceSourceInput.SelectedIndexChanged += (_, _) => UpdateAudioSourceControls();
        recordAudioCheckbox.CheckedChanged += (_, _) => UpdateAudioSourceControls();
        UpdateAudioSourceControls();
    }

    private void UpdateAudioSourceControls()
    {
        if (voiceSourceInput is null) return;
        voiceSourceInput.Enabled = recordAudioCheckbox.Enabled && recordAudioCheckbox.Checked;
        voiceSourceHint.Visible = recordAudioCheckbox.Checked;
        voiceSourceHint.Text = SelectedVoiceSource.Instructions;
        historyToolTip.SetToolTip(voiceSourceInput, SelectedVoiceSource.Instructions);
    }
}
