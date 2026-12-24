using System.Collections.Generic;
using System.Linq;
using Common.Contracts.Shared;

namespace Business.Shared;

/// <summary>Collects field messages so that one refusal names every problem, then throws <c>validation_failed</c>.</summary>
public sealed class FieldErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(System.StringComparer.Ordinal);

    public bool Any => _errors.Count > 0;

    public FieldErrors Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var messages))
            _errors[field] = messages = [];
        messages.Add(message);
        return this;
    }

    public void ThrowIfAny()
    {
        if (Any)
            throw Failure();
    }

    public AppException Failure() => new(ErrorCodes.ValidationFailed, _errors.First().Value[0])
    {
        Errors = _errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), System.StringComparer.Ordinal),
    };

    public static AppException One(string field, string message) => new FieldErrors().Add(field, message).Failure();
}
