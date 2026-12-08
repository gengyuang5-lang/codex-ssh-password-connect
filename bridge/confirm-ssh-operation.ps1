param(
    [ValidateRange(1, 90)]
    [int]$TimeoutSeconds = 50
)

$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    $detail = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($raw)) | ConvertFrom-Json
    if (-not [Environment]::UserInteractive) { exit 2 }
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    $form = New-Object Windows.Forms.Form
    $form.Text = 'Agent SSH 审批'
    $form.StartPosition = 'CenterScreen'
    $form.ClientSize = [Drawing.Size]::new(680, 390)
    $form.MinimumSize = [Drawing.Size]::new(530, 320)
    $form.TopMost = $true
    $form.ShowInTaskbar = $true

    $heading = New-Object Windows.Forms.Label
    $heading.Text = '确认这一次 SSH 操作'
    $heading.Font = [Drawing.Font]::new('Segoe UI', [single]11, [Drawing.FontStyle]::Bold)
    $heading.Location = [Drawing.Point]::new(12, 12)
    $heading.AutoSize = $true
    $form.Controls.Add($heading)

    $text = New-Object Windows.Forms.TextBox
    $text.Multiline = $true
    $text.ReadOnly = $true
    $text.ScrollBars = 'Both'
    $text.WordWrap = $true
    $text.Font = [Drawing.Font]::new('Consolas', 10)
    $text.Location = [Drawing.Point]::new(12, 42)
    $text.Size = [Drawing.Size]::new(656, 296)
    $text.Anchor = 'Top, Bottom, Left, Right'
    $details = foreach ($item in $detail.PSObject.Properties) {
        $value = [string]$item.Value
        $value = [regex]::Replace($value, '[\p{Cf}\p{Cc}-[\r\n\t]]', { param($m) '\u{0:X4}' -f [int][char]$m.Value })
        $value = $value -replace '\r\n?|\n', "`r`n"
        "{0}: {1}" -f $item.Name, $value
    }
    $text.Text = $details -join "`r`n`r`n"
    $form.Controls.Add($text)

    $cancel = New-Object Windows.Forms.Button
    $cancel.Text = '取消'
    $cancel.DialogResult = 'Cancel'
    $cancel.Location = [Drawing.Point]::new(470, 350)
    $cancel.Size = [Drawing.Size]::new(92, 28)
    $cancel.Anchor = 'Bottom, Right'
    $form.Controls.Add($cancel)
    $form.CancelButton = $cancel
    $form.AcceptButton = $cancel
    $form.ActiveControl = $cancel

    $allow = New-Object Windows.Forms.Button
    $allow.Text = '允许本次'
    $allow.DialogResult = 'Yes'
    $allow.Location = [Drawing.Point]::new(576, 350)
    $allow.Size = [Drawing.Size]::new(92, 28)
    $allow.Anchor = 'Bottom, Right'
    $form.Controls.Add($allow)

    $countdown = New-Object Windows.Forms.Label
    $countdown.Location = [Drawing.Point]::new(12, 356)
    $countdown.AutoSize = $true
    $countdown.Anchor = 'Bottom, Left'
    $countdown.Text = "剩余 $TimeoutSeconds 秒"
    $form.Controls.Add($countdown)
    $clock = New-Object Diagnostics.Stopwatch
    $timer = New-Object Windows.Forms.Timer
    $timer.Interval = 250
    $timer.Add_Tick({
        $remaining = [int][Math]::Ceiling($TimeoutSeconds - $clock.Elapsed.TotalSeconds)
        if ($remaining -le 0) {
            $timer.Stop()
            $form.DialogResult = 'Abort'
            $form.Close()
        } else {
            $countdown.Text = "剩余 $remaining 秒"
        }
    })
    $form.Add_Shown({
        $form.Activate()
        [void]$cancel.Focus()
        $clock.Start()
        $timer.Start()
    })
    try {
        $result = $form.ShowDialog()
    } finally {
        $timer.Dispose()
        $form.Dispose()
    }
    if ($result -eq [Windows.Forms.DialogResult]::Yes) { exit 0 }
    if ($result -eq [Windows.Forms.DialogResult]::Abort) { exit 3 }
    exit 1
} catch {
    [Console]::Error.WriteLine('Unable to display the local SSH approval dialog.')
    exit 2
}
