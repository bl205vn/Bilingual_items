namespace BilingualItems.DebugHarness;

public sealed class ModConfig
{
    public bool EnableFileQueueIpc { get; set; } = true;
    public int IpcPollIntervalTicks { get; set; } = 15;
    public int DefaultSettleFrames { get; set; } = 4;
    public bool CaptureCompositedLayer { get; set; } = true;
    public bool CaptureUiLayer { get; set; } = true;
    public string AutoLoadSaveFolder { get; set; } = string.Empty;
    public bool FreezeTimeDuringSuite { get; set; } = true;
}
