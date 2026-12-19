using CommunityToolkit.Mvvm.ComponentModel;

namespace OasisManager.App;

public sealed class ProfileStatusViewModel : ObservableObject
{
    private string process = "stopped";
    private string automation = "stopped";
    private string connection = "disconnected";
    public string Process { get => process; set => SetProperty(ref process, value); }
    public string Automation { get => automation; set => SetProperty(ref automation, value); }
    public string Connection { get => connection; set => SetProperty(ref connection, value); }
}
