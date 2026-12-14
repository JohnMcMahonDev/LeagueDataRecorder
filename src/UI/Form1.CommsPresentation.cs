
namespace League_Data_Recorder;

public partial class Form1
{
    private IReadOnlyDictionary<string, string> displayedShareChampions = new Dictionary<string, string>();

    private void ClearCommsShares()
    {
        ResetCommsAnalysis();
        displayedShareChampions = new Dictionary<string, string>();
    }

    private void UpdateCommsShares(TranscriptionResult? transcript, IReadOnlyDictionary<string, string>? roles,
        IReadOnlyDictionary<string, string> champions, CommsAnalysisReport? report = null)
    {
        ClearCommsShares();
        if (transcript is null) return;
        displayedShareChampions = new Dictionary<string, string>(champions);
        SetCommsAnalysisInput(transcript, roles, report);
    }
}
