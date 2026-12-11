Option Explicit

Dim shell, fileSystem
Set shell = CreateObject("WScript.Shell")
Set fileSystem = CreateObject("Scripting.FileSystemObject")

shell.CurrentDirectory = fileSystem.GetParentFolderName(WScript.ScriptFullName)
shell.Run """" & shell.ExpandEnvironmentStrings("%ComSpec%") & """ /d /c npx electron .", 0, False
