using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Represents an autonomous agent tool capable of inspecting or mutating RimWorld colony state.
    /// </summary>
    public interface ITool
    {
        /// <summary>
        /// Unique function name matching the OpenAI tool definition.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Human/LLM-readable description of what this tool performs.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// OpenAI-compatible JSON Schema object describing expected tool arguments.
        /// </summary>
        object ParametersSchema { get; }

        /// <summary>
        /// Executes the tool asynchronously with parsed JSON arguments.
        /// Threading safety: implementations MUST dispatch all Verse/RimWorld calls to the main thread.
        /// </summary>
        /// <param name="args">Parsed JSON parameters.</param>
        /// <returns>A task resolving to the serialized JSON response string.</returns>
        Task<string> Execute(JObject args);
    }
}
