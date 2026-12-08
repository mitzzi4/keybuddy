@echo off
cd /d "%~dp0"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize /target:winexe /out:KeyBuddy.exe /win32icon:KeyBuddy.ico /resource:avatar.png,avatar.png /r:System.Windows.Forms.dll /r:System.Drawing.dll KeyBuddy.cs

