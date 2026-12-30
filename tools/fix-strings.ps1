# Repairs Cyrillic strings damaged by an earlier ANSI round-trip. ASCII-only source.
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Str([int[]]$codes) { -join ($codes | ForEach-Object { [char]$_ }) }

$openFail = Str @(0x41D,0x435,0x20,0x443,0x434,0x430,0x43B,0x43E,0x441,0x44C,0x20,0x43E,0x442,0x43A,0x440,0x44B,0x442,0x44C,0x20,0x444,0x430,0x439,0x43B)
$drag = Str @(0x41E,0x442,0x43A,0x440,0x44B,0x442,0x44C,0x20,0x432,0x20)
$dash = [string][char]0x2014

$p1 = 'M:\ProPlayer\src\ProPlayer\Media\VideoPlayer.cs'
$l1 = [System.IO.File]::ReadAllLines($p1, [System.Text.Encoding]::UTF8)
for ($i = 0; $i -lt $l1.Count; $i++) {
    if ($l1[$i] -like '*string.IsNullOrWhiteSpace(err)*') {
        $l1[$i] = '            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "' + $openFail + '" : err);'
    }
}
[System.IO.File]::WriteAllLines($p1, $l1, $utf8)

$p2 = 'M:\ProPlayer\src\ProPlayer\MainWindow.xaml.cs'
$l2 = [System.IO.File]::ReadAllLines($p2, [System.Text.Encoding]::UTF8)
for ($i = 0; $i -lt $l2.Count; $i++) {
    if ($l2[$i] -like '*DragUIOverride.Caption*') {
        $l2[$i] = '        e.DragUIOverride.Caption = "' + $drag + 'ProPlayer";'
    }
    if ($l2[$i] -like '*Title = $"*') {
        $l2[$i] = '            Title = $"{name} ' + $dash + ' ProPlayer";'
    }
}
[System.IO.File]::WriteAllLines($p2, $l2, $utf8)

'fixed'
