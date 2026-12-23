using System.ComponentModel;
using System.ServiceProcess;

namespace BatteryGuard.Service;

public static class DriverStarter
{
    private const string ServiceName = "AppleSMC";

    /// <summary>Returns null when the driver is RUNNING, otherwise an English message for the log.</summary>
    public static string? EnsureRunning(TimeSpan timeout)
    {
        try
        {
            using var controller = new ServiceController(ServiceName);
            if (controller.Status == ServiceControllerStatus.Running) return null;
            if (controller.Status != ServiceControllerStatus.StartPending) controller.Start();

            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                controller.Refresh();
                if (controller.Status == ServiceControllerStatus.Running) return null;
                if (DateTime.UtcNow >= deadline)
                    return $"SMC driver did not start within {timeout.TotalSeconds:0} seconds.";
                Thread.Sleep(200);
            }
        }
        catch (InvalidOperationException e) when (IsNotInstalled(e))
        {
            return "SMC driver not installed.";
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1060)
        {
            return "SMC driver not installed.";
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            return $"Could not start SMC driver: {e.Message}";
        }
    }

    private static bool IsNotInstalled(Exception e) =>
        e.Message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
        e.Message.Contains("tidak ditemukan", StringComparison.OrdinalIgnoreCase) ||
        e.InnerException is Win32Exception { NativeErrorCode: 1060 };
}
