# In-game check of the files of Rewind\HD: loads a given stage through Quick Race and takes a
# screenshot at the start line. Dot-source after cmr-test.ps1:
#   . .\tools\dev\cmr-test.ps1; . .\tools\dev\hd-test.ps1
#   Test-HdStage 0 0 'spa11'            # country index, stage index, screenshot name
#   Test-HdStage 0 0 'spa11' 6          # and a second screenshot after 6 seconds of driving
#   Test-HdCountry 0 7 'spa'            # every stage of a country
# Country indices: 0 Spain, 1 UK, 2 Greece, 3 USA, 4 Japan, 5 Sweden, 6 Australia, 7 Finland.
# The stage is forced by patching the running game's random pick (0x41f813 in the 1.0
# executable: mov bl, country / mov byte [esp+8], stage / jmp to the store); the game is
# restarted for every stage, so nothing stays patched.

function Test-HdStage([int]$Country, [int]$Stage, [string]$Name, [int]$Drive = 0, [string]$Dir = (GameDir)) {
  Get-Process cmr4 -ErrorAction SilentlyContinue | Stop-Process -Force
  Get-Process scrnsave.scr -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Milliseconds 800
  $p = Launch $Dir
  if (-not $p) { return "${Name}: the game did not start" }
  Start-Sleep 14; Focus; Start-Sleep 1
  Poke 0x41f813 ('b3{0:x2}c6442408{1:x2}eb3e' -f $Country, $Stage) | Out-Null
  Press enter; Start-Sleep 4; Press enter; Start-Sleep 6
  Seq @('right','right','right'); Start-Sleep 1
  Press enter; Start-Sleep 4; Press enter; Start-Sleep 16
  $alive = [bool](Get-Process cmr4 -ErrorAction SilentlyContinue)
  $shot = if ($alive) { Focus; Shot $Name } else { '' }
  if ($alive -and $Drive -gt 0) {  # a few seconds down the road, for a second look
    [CmrW]::Key($SC['up'], $true, $false); Start-Sleep $Drive; [CmrW]::Key($SC['up'], $true, $true)
    $shot += ' ' + (Shot ($Name + '_road'))
    $alive = [bool](Get-Process cmr4 -ErrorAction SilentlyContinue)
  }
  $files = @(Get-Content (Join-Path $Dir 'CMR04Rewind.log') -ErrorAction SilentlyContinue | Select-String 'Files:' | ForEach-Object { $_.Line.Trim() })
  $mem = if ($alive) { [math]::Round((Get-Process cmr4).VirtualMemorySize64 / 1MB) } else { 0 }
  "{0}: {1}, {2} MB virtual, {3} | {4}" -f $Name, $(if ($alive) { 'running' } else { 'CRASHED' }), $mem, ($files -join '; '), $shot
}

function Test-HdCountry([int]$Country, [int]$Stages, [string]$Name, [int]$Drive = 0, [string]$Dir = (GameDir)) {
  foreach ($s in 0..($Stages - 1)) { Test-HdStage $Country $s ("{0}_{1}" -f $Name, $s) $Drive $Dir }
  Get-Process cmr4 -ErrorAction SilentlyContinue | Stop-Process -Force
}
