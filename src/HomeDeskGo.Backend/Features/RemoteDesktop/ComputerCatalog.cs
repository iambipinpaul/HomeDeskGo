using System.Net;
using HomeDeskGo.Contracts.Contracts.RemoteDesktop;

namespace HomeDeskGo.Backend.Features.RemoteDesktop;

public sealed class ComputerCatalog
{
    private readonly Dictionary<string, RdpComputer> _targets = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ComputerSummary> Computers { get; }

    public ComputerCatalog(IConfiguration configuration)
    {
        IConfigurationSection computers = configuration.GetSection("Rdp:Computers");
        if (!string.IsNullOrEmpty(computers.Value))
            throw new InvalidOperationException("Rdp:Computers must be an array.");

        var summaries = new List<ComputerSummary>();
        foreach (IConfigurationSection entry in computers.GetChildren())
        {
            if (entry.Key != summaries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidOperationException("Rdp:Computers must use consecutive indexes starting at zero.");

            RdpComputer computer = ReadComputer(entry);
            if (!_targets.TryAdd(computer.Id, computer))
                throw new InvalidOperationException($"{entry.Path}:Id must be unique.");

            summaries.Add(new ComputerSummary(computer.Id, computer.Name));
        }

        Computers = summaries.AsReadOnly();
    }

    public RdpComputer? Find(string id) => _targets.GetValueOrDefault(id);

    private static RdpComputer ReadComputer(IConfigurationSection entry)
    {
        if (entry.GetChildren().Any(child => !AllowedFields.Contains(child.Key) || child.GetChildren().Any()))
            throw new InvalidOperationException($"{entry.Path} has an unsupported field.");

        string? id = entry["Id"];
        if (string.IsNullOrEmpty(id) || !char.IsAsciiLetterOrDigit(id[0]) ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            throw new InvalidOperationException($"{entry.Path}:Id must be a stable identifier.");

        string? name = entry["Name"];
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException($"{entry.Path}:Name is required.");

        string? host = entry["Host"];
        if (string.IsNullOrWhiteSpace(host) || !IsValidHost(host))
            throw new InvalidOperationException($"{entry.Path}:Host must be a private IP address or DNS name.");

        if (!int.TryParse(entry["Port"], out int port) || port is < 1 or > 65535)
            throw new InvalidOperationException($"{entry.Path}:Port must be between 1 and 65535.");

        return new RdpComputer(id, name, host, port);
    }

    private static readonly HashSet<string> AllowedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Id", "Name", "Host", "Port",
        "UserName" // Accept legacy configuration without exposing a Windows account to the browser.
    };

    private static bool IsValidHost(string host)
    {
        if (IPAddress.TryParse(host, out IPAddress? address))
            return RdpComputer.IsPrivateAddress(address);

        // The relay also checks resolved addresses when connecting.
        return Uri.CheckHostName(host) == UriHostNameType.Dns && !host.All(c => char.IsAsciiDigit(c) || c == '.');
    }
}
