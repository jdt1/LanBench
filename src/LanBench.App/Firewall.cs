using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LanBench.App;

internal static class Firewall
{
    private static readonly string[] Names = ["LanBench TCP", "LanBench UDP", "LanBench ICMP"];
    public static int Configure(bool remove)
    {
        dynamic? policy = null;
        try
        {
            policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!);
            foreach (string name in Names) { try { policy!.Rules.Remove(name); } catch (COMException) { } }
            if (remove) return 0;
            Add(policy!, Names[0], 6, "45872", true);
            Add(policy!, Names[1], 17, "45871,45873", true);
            Add(policy!, Names[2], 1, "", false);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "LanBench firewall setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally { if (policy is not null) Marshal.FinalReleaseComObject(policy); }
    }
    private static void Add(dynamic policy, string name, int protocol, string ports, bool program)
    {
        dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule")!)!;
        try
        {
            rule.Name = name; rule.Description = "LanBench portable LAN performance tool; local subnet only.";
            rule.Protocol = protocol; rule.Direction = 1; rule.Action = 1; rule.Enabled = true;
            rule.Profiles = int.MaxValue; rule.RemoteAddresses = "LocalSubnet";
            if (program) { rule.ApplicationName = Environment.ProcessPath!; rule.LocalPorts = ports; }
            else rule.IcmpTypesAndCodes = "8:*";
            policy.Rules.Add(rule);
        }
        finally { Marshal.FinalReleaseComObject(rule); }
    }
    public static async Task<int> LaunchAsync(bool remove)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!, remove ? "--firewall-remove" : "--firewall-enable") { UseShellExecute = true, Verb = "runas" };
        using var child = Process.Start(info) ?? throw new IOException("Could not start firewall setup.");
        await child.WaitForExitAsync();
        return child.ExitCode;
    }
}
