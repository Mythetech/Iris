using System;
using EasyNetQ.Management.Client;
using Iris.Brokers.Exceptions;
using Iris.Brokers.Models;
using ConnectorProviders = Iris.Contracts.Brokers.Models.ConnectorProviders;

namespace Iris.Brokers.RabbitMQ
{
    public class RabbitMqConnector : IConnector
    {
        /// <summary>RabbitMQ's own default virtual host, and the one a broker always has.</summary>
        public const string DefaultVHost = "/";

        public RabbitMqConnector()
        {
        }

        public string Provider { get => ConnectorProviders.RabbitMq; }

        /// <summary>
        /// The address a connection is known by. Each virtual host is a connection of its own;
        /// the default one keeps the bare broker address.
        /// </summary>
        public static string AddressFor(Uri endpoint, string vhost)
        {
            var broker = endpoint.GetLeftPart(UriPartial.Authority);
            return vhost == DefaultVHost ? broker : $"{broker}/{Uri.EscapeDataString(vhost)}";
        }

        /// <summary>The address <paramref name="data"/> connects to, worked out without connecting.</summary>
        public static string AddressFor(ConnectionData data) => AddressFor(EndpointOf(data), VHostOf(data));

        private static string VHostOf(ConnectionData? data)
            => string.IsNullOrWhiteSpace(data?.VHost) ? DefaultVHost : data.VHost.Trim();

        private static Uri EndpointOf(ConnectionData data)
            => new(string.IsNullOrWhiteSpace(data.ConnectionString) ? data.Uri ?? "" : data.ConnectionString);

        private ManagementClient CreateClient(ConnectionData data)
        {
            if (string.IsNullOrWhiteSpace(data.ConnectionString) && string.IsNullOrWhiteSpace(data.Uri))
            {
                throw new InvalidConnectionException("Connection string or uri required");
            }
            
            return new ManagementClient(EndpointOf(data), data.Username ?? "", data.Password ?? "");
        }


        public Task<IConnection?> ConnectAsync(ConnectionData data, bool discoverEndpoints = true)
            => ConnectAsync(data, CancellationToken.None, discoverEndpoints);

        public async Task<IConnection?> ConnectAsync(ConnectionData data, CancellationToken cancellationToken, bool discoverEndpoints = true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var client = CreateClient(data);

            // The vhost belongs to the connection, not to the connector. The connector is a DI
            // singleton, so a second RabbitMQ broker used to silently repoint the first
            // connection's sends, reads and inspections at its own vhost.
            //
            // It is also asked for rather than guessed. The old rule was "the username, unless
            // it is guest, in which case /", which meant a self-hosted broker with user admin on
            // the default vhost issued GetVhostAsync("admin") and PublishAsync("admin", ...),
            // both 404. Tests only ever used guest, so the guess always happened to be right.
            var vhost = VHostOf(data);

            var connection = new RabbitMqConnection(new ConnectionMetadata()
            {
                Connector = this,

            }, client, vhost);

            if (discoverEndpoints && connection != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await connection.GetEndpointsAsync();
            }

            return connection;
        }
    }
}

