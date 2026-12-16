// 一键取消自启动：把「启动」文件夹里的自由收纳快捷方式删掉
using System;
using System.IO;
using System.Windows.Forms;

static class AutoStartOff
{
    [STAThread]
    static void Main()
    {
        try
        {
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string lnk = Path.Combine(startup, "自由收纳.lnk");
            bool had = File.Exists(lnk);
            if (had) File.Delete(lnk);

            // 顺手清理可能存在的「任务计划」以外的老式 Run 项
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k != null && k.GetValue("自由收纳") != null) k.DeleteValue("自由收纳", false);
                }
            }
            catch { }

            MessageBox.Show(had ? "已取消开机自启动。\n\n（快捷方式已删除，下次开机不会再自动运行）"
                                : "当前本来就没有设置开机自启动，无需取消。",
                "一键取消自启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("取消失败：" + ex.Message, "一键取消自启动", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}