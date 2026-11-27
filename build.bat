@echo off
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /out:BatteryTray.exe Program.cs
if %errorlevel% neq 0 exit /b %errorlevel%
echo Built BatteryTray.exe successfully.
