# 贡献指南（Contributing）

感谢你对「自由收纳」的关注！欢迎提交 Issue 反馈问题、提出建议，或发起 Pull Request 改进代码。

## 环境要求
- Windows 10 / 11 64 位
- 系统自带 .NET Framework 4.x（无需安装 .NET SDK 或 Visual Studio）

## 本地编译
无需 SDK / IDE，使用系统自带编译器即可：

```powershell
# 在仓库根目录执行
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

编译产物输出到 `bin\自由收纳.exe`。

## 源码结构
- `src/BarsV6.cs` — 主程序（窗口、区域、收纳逻辑、托盘）
- `src/AutoStartAdd.cs` — 添加自启动工具
- `src/AutoStartDel.cs` — 取消自启动工具
- `src/app.manifest` — 程序清单（普通用户权限，不申请管理员）
- `src/build.ps1` — 编译脚本
- `icon/free.ico` — 程序图标

## 提交建议
- 一次提交只做一件事，commit 信息用简洁中文或英文说明改动。
- 不要提交本机收纳数据、日志、备份文件（`.gitignore` 已忽略常见目录）。
- 改动 UI 或收纳行为后，请在多开、换背景、移出/释放等场景自测。
- 报告问题时请附上：系统版本、程序版本、复现步骤、相关报错截图。

## 行为准则
请保持友善、尊重。讨论聚焦于产品与技术，不进行人身攻击或无关引战。
