if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke'){throw 'Guest only'}
. "$PSScriptRoot/UI.ps1"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$h=[HeroDualUI]::GetForegroundWindow()
$el=[Windows.Automation.AutomationElement]::FromHandle($h)
$el.Current|Select-Object Name,ClassName,ProcessId|Format-List|Out-File C:\HeroResults\foreground.txt
Get-Process -Id $el.Current.ProcessId | Select-Object Id,ProcessName,Path |Out-String|Add-Content C:\HeroResults\foreground.txt
$bounds=[Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp=[Drawing.Bitmap]::new($bounds.Width,$bounds.Height)
$g=[Drawing.Graphics]::FromImage($bmp)
try{$g.CopyFromScreen(0,0,0,0,$bmp.Size);$bmp.Save('C:\HeroResults\guest-screen.png')}finally{$g.Dispose();$bmp.Dispose()}
