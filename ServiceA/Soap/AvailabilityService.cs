using CoreWCF;
using Events.Rpc;
using Grpc.Core;
using System.Runtime.Serialization;

namespace ServiceA.Soap;

[ServiceContract(Namespace = "urn:scm:events")]
public interface IAvailability
{
    [OperationContract]
    Task<AvailabilityResult> GetAvailability(string resourceId);
}

[DataContract(Namespace = "urn:scm:events")]
public class AvailabilityResult
{
    [DataMember]
    public string ResourceId { get; set; } = "";

    [DataMember]
    public int Remaining { get; set; }
}

public class AvailabilityService : IAvailability
{
    private readonly Capacity.CapacityClient client;

    public AvailabilityService(Capacity.CapacityClient client)
    {
        this.client = client;
    }

    public async Task<AvailabilityResult> GetAvailability(string resourceId)
    {
        try
        {
            var result = await client.ReadAsync(new ResourceRequest
            {
                ResourceId = resourceId
            });

            return new AvailabilityResult
            {
                ResourceId = result.ResourceId,
                Remaining = result.Remaining
            };
        }
        catch (RpcException ex)
            when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new FaultException("Unknown resource ID.");
        }
    }
}
