namespace RimAssistant.Core
{
    /// <summary>
    /// Schema definition for a tool available to the agent.
    /// </summary>
    public class ToolSchema
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public object Parameters { get; set; }
    }
}
