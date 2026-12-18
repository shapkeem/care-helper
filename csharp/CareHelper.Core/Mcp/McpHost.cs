namespace CareHelper.Mcp;

public sealed class McpHost : IDisposable
{
    public McpServer Server { get; }
    public McpTools Tools { get; }

    public McpHost(Api api, McpEvents events, IMcpUi ui)
    {
        Tools = new McpTools(api, events, ui);
        Server = new McpServer(new McpRpc(() => Tools.All), Path.Combine(AppInfo.AppDataDir, "mcp.json"));
    }

    public void Start() => Server.Start();
    public void Dispose() => Server.Dispose();
}
