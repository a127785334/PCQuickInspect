using System;
using System.Windows;

namespace PCQuickInspect
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (s, args) =>
            {
                args.Handled = true;
                MessageBox.Show(
                    "讀取部分硬體資訊時發生未預期的錯誤：\n" + args.Exception.Message,
                    "SXPC-電腦硬體狀態監控",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            };
        }
    }
}
