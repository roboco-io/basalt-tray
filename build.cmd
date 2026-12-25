@echo off
%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /optimize /target:winexe /win32manifest:"%~dp0app.manifest" /r:System.Web.Extensions.dll /out:"%~dp0BasaltTray.exe" "%~dp0BasaltTray.cs"
