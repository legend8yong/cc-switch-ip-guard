Set sh = CreateObject("WScript.Shell")
Set fs = CreateObject("Scripting.FileSystemObject")
sh.Run Chr(34) & fs.BuildPath(fs.GetParentFolderName(WScript.ScriptFullName), "CCSwitchIpGuard.exe") & Chr(34) & " --silent", 0, False
