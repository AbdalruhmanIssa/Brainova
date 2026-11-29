namespace Brainova.BLL.Exceptions
{
    /// <summary>
    /// The LLM could not give a usable answer (unreachable, error status, timeout,
    /// broken reply). Not an ApiException on purpose: callers always catch it and
    /// fall back to the template, so it never reaches the client as an error.
    /// </summary>
    public sealed class LlmClientException : Exception
    {
        public LlmClientException(string message, Exception? inner = null) : base(message, inner) { }
    }
}
