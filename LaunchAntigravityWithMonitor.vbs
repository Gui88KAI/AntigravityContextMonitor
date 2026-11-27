Option Explicit
Dim sh, fso, scriptDir, monitorExe, agyExe, candidates, p

Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")

scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
monitorExe = fso.BuildPath(scriptDir, "AntigravityContextMonitor.exe")

If fso.FileExists(monitorExe) Then
    sh.Run """" & monitorExe & """", 0, False
End If

agyExe = sh.ExpandEnvironmentStrings("%ANTIGRAVITY_EXE%")
If agyExe = "%ANTIGRAVITY_EXE%" Or Not fso.FileExists(agyExe) Then
    agyExe = ""
    candidates = Array( _
        sh.ExpandEnvironmentStrings("%LOCALAPPDATA%\Programs\Antigravity\Antigravity.exe"), _
        sh.ExpandEnvironmentStrings("%LOCALAPPDATA%\Antigravity\Antigravity.exe"), _
        sh.ExpandEnvironmentStrings("%ProgramFiles%\Antigravity\Antigravity.exe"), _
        "D:\Antigravity\Antigravity.exe" _
    )
    For Each p In candidates
        If fso.FileExists(p) Then
            agyExe = p
            Exit For
        End If
    Next
End If

If agyExe <> "" Then
    sh.Run """" & agyExe & """", 1, False
End If
