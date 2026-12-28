namespace MicroCommerce.ServiceDefaults;

/// <summary>
/// Thrown when an aggregate's invariant would be broken. The message is written in domain terms,
/// because the service returns it to the client as the problem detail.
/// </summary>
public class DomainRuleViolationException(string message) : Exception(message);
