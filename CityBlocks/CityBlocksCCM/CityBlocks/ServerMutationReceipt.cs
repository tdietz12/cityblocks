namespace CityBlocks.CloudCode
{
    public sealed class ServerMutationReceipt
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public string PayloadHash { get; set; } = "";
        public string Status { get; set; } = "pending";
        public string ResultJson { get; set; } = "";
    }
}
