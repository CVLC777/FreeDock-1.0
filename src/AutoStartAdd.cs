// 一键添加自启动：在「启动」文件夹里给自由收纳建一个快捷方式
using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

static class AutoStart
{
    [STAThread]
    static void Main()
    {
        try
        {
            string exe = FindTarget();
            if (exe == null)
            {
                MessageBox.Show("没找到「自由收纳.exe」。\n请把本程序放在自由收纳.exe 同一个文件夹里再运行。",
                    "一键添加自启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string lnk = Path.Combine(startup, "自由收纳.lnk");

            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            Type t = sc.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
            t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exe + ",0" });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "自由收纳 · 开机自动启动" });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);

            MessageBox.Show("已设置为开机自启动。\n\n快捷方式：" + lnk +
                "\n指向：" + exe + "\n\n不想要了，就运行「一键取消自启动」。",
                "一键添加自启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("设置失败：" + ex.Message, "一键添加自启动", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    static string FindTarget()
    {
        string self = Path.GetDirectoryName(Application.ExecutablePath);
        string a = Path.Combine(self, "自由收纳.exe");
        if (File.Exists(a)) return a;
        string[] also = new string[] { @"E:\自由收纳\自由收纳.exe", @"D:\自由收纳\自由收纳.exe" };
        foreach (string p in also) if (File.Exists(p)) return p;
        return null;
    }
}