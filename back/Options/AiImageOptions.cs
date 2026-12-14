namespace ERental.Options;

public class AiImageOptions
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:8188";

    public string WorkflowsDir { get; set; } = "ComfyWorkflows";

    public int PollIntervalMs { get; set; } = 1200;

    public int TimeoutSeconds { get; set; } = 600;
}
