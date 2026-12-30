namespace RevolutReplica.Identity.Api.Endpoints.Authentication;

public sealed record ConsentViewModel(string ApplicationName, IReadOnlyList<string> Scopes);
