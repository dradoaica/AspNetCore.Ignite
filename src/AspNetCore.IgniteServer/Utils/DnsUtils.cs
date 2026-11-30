using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace AspNetCore.IgniteServer.Utils;

internal static class DnsUtils
{
    internal static string GetLocalIpAddress() => GetLocalIpAddress(Dns.GetHostEntry(Dns.GetHostName()).AddressList);

    /// <summary>
    ///     The IPv4 address of <paramref name="addresses" /> that comes first in ordinal text order, so that every
    ///     start picks the same one, however the resolver orders them.
    /// </summary>
    /// <exception cref="InvalidOperationException">No address is an IPv4 address.</exception>
    internal static string GetLocalIpAddress(IEnumerable<IPAddress> addresses) =>
        addresses.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
            .Select(ip => ip.ToString())
            .Order(StringComparer.Ordinal)
            .FirstOrDefault() ??
        throw new InvalidOperationException("Local IP Address Not Found!");
}
