<#
.SYNOPSIS
  A window of another program that takes every drop, and logs what it was offered and what it got (drag_out_lab): the size of
  everything, and the words themselves only of a text that begins with BC-TEST.

.DESCRIPTION
  Started by drive.ps1. The arguments are LOG X Y WIDTH HEIGHT: the file to write to, and where the window stands, in pixels. It
  runs until its window is closed.

.EXAMPLE
  powershell -STA -File receiver.ps1 C:\lab\drag\receiver.log 470 40 640 520
#>
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$log = $args[0]
<#
.SYNOPSIS
  Writes a line with its time to the log, at once: the driver reads it while the window lives.
.PARAMETER Text
  The line.
#>
function Say($Text) { [IO.File]::AppendAllText($log, ("{0:HH:mm:ss.fff} {1}`r`n" -f (Get-Date), $Text)) }
$form = New-Object Windows.Forms.Form
$form.Text = 'BC-TEST receiver'
$form.StartPosition = 'Manual'
$form.Bounds = New-Object Drawing.Rectangle ([int]$args[1]), ([int]$args[2]), ([int]$args[3]), ([int]$args[4])
$form.AllowDrop = $true
$form.add_DragEnter({ $_.Effect = 'Copy'; Say ('enter formats=' + ($_.Data.GetFormats($false) -join '|') + ' allowed=' + $_.AllowedEffect) })
$form.add_DragLeave({ Say 'leave' })
$form.add_Activated({ Say 'has the keyboard' })
$form.add_Deactivate({ Say 'lost the keyboard' })
$form.add_DragDrop({
    $data = $_.Data
    $parts = @('drop')
    if ($data.GetDataPresent('FileDrop')) {
        $files = @($data.GetData('FileDrop'))
        $parts += 'files=' + $files.Count + '[' + (($files | ForEach-Object { if (Test-Path -LiteralPath $_) { (Split-Path $_ -Leaf) + ':' + (Get-Item -LiteralPath $_).Length } else { 'MISSING' } }) -join ', ') + ']'
    }
    foreach ($format in 'UnicodeText', 'HTML Format', 'Rich Text Format') {
        if ($data.GetDataPresent($format)) {
            $got = $data.GetData($format)
            $parts += $format + '=' + $(if ($null -eq $got) { 'NULL' } else { ([string]$got).Length }) +
                $(if ($format -eq 'UnicodeText' -and "$got".StartsWith('BC-TEST')) { '{' + "$got".Replace("`r", '\r').Replace("`n", '\n') + '}' })
        }
    }
    Say ($parts -join ' ')
})
$form.add_FormClosed({ [Windows.Forms.Application]::ExitThread() })

# Started without a console window, a process has its first window hidden by Windows, whatever it asks for: shown twice.
$form.Show(); $form.Hide(); $form.Show()
Say 'ready'
[Windows.Forms.Application]::Run()
