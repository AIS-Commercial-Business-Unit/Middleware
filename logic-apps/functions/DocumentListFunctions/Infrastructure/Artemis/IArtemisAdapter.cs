namespace DocumentListFunctions.Infrastructure.Artemis;

public interface IArtemisAdapter
{
    void SendListRequest(string requestId, string policyNumber);
}
