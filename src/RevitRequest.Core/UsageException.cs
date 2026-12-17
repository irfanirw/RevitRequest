namespace RevitRequest.Core;

/// <summary>Bad user input (unknown option, malformed filter, ...). Shown without a stack trace.</summary>
public sealed class UsageException(string message) : Exception(message);
