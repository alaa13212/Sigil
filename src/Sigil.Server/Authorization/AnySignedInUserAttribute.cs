namespace Sigil.Server.Authorization;

/// <summary>
/// Marks an endpoint that every signed-in user may call because its answer is limited to what they can see or own.
/// An endpoint with neither this mark nor a permission is taken for a forgotten check and fails the tests.
/// </summary>
/// <param name="reason">How the endpoint limits itself to the caller.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AnySignedInUserAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
