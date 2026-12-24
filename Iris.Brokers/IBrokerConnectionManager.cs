namespace Iris.Brokers
{
    public interface IBrokerConnectionManager
    {
        public Task<List<EndpointDetails>> GetEndpointsAsync();

        /// <summary>Adds the connection unless one is already live at its address.</summary>
        public Task AddConnectionAsync(IConnection connection);

        /// <summary>Adds the connection, taking the place of any already live at its address.</summary>
        public Task AddOrReplaceConnectionAsync(IConnection connection);

        public List<IConnector> GetProviders();

        public Task<IConnection?> GetConnectionAsync(string address);

        public Task<List<IConnection>> GetConnectionsAsync();

        public Task<bool> RemoveConnectionAsync(string address);
    }
}

