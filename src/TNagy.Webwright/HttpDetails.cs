namespace TNagy.Webwright;

/// <summary>One header of a request or a response.</summary>
public sealed record Header(string Name, string Value);

/// <summary>The address of the server that answered a response.</summary>
public sealed record ServerAddress(string IpAddress, int Port);

/// <summary>The TLS details of a response served over HTTPS. Times are seconds since the epoch.</summary>
public sealed record ResponseSecurityDetails(string Issuer, string Protocol, string SubjectName, double ValidFrom, double ValidTo);
