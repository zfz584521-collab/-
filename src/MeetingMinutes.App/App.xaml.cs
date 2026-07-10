namespace MeetingMinutes.App;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Local\\MeetingMinutes.App.SingleInstance";
    private System.Threading.Mutex? singleInstanceMutex;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        this.singleInstanceMutex = new System.Threading.Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "会议记录程序已经在运行中。",
                "会议记录",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        this.singleInstanceMutex?.ReleaseMutex();
        this.singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
