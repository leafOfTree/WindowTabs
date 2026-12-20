# Run with 32-bit Windows PowerShell after building WindowTabs.sln (Debug).
$ErrorActionPreference = 'Stop'
$exe = Resolve-Path "$PSScriptRoot/../../../../WtProgram/bin/Debug/WindowTabs.exe"
$assembly = [Reflection.Assembly]::LoadFrom($exe)
$registry = $assembly.GetType('Bemo.Commands').GetProperty('all').GetValue($null)
foreach ($lang in 'en','zh','zh-Hant','ja','ko','ar','es','fr','de','pt-BR','it','nl','pl','id','tr','vi','ru','uk','hi','th') {
    $field = switch ($lang) { 'zh-Hant' { 'zhHant' } 'pt-BR' { 'pt' } default { $lang } }
    $rows = foreach ($command in $registry) {
        if (!$command.listed) { continue }
        [ordered]@{
            id = $command.id
            category = $command.category.ToString()
            name = $command.text.caption.$field
            description = $command.text.description.$field
            keywords = $command.text.keywords.$field
        }
    }
    $listing = $assembly.GetType('Bemo.CommandLine').GetMethod('listing').Invoke($null,@())
    $ids = $listing -split '\r?\n' | ForEach-Object { ($_ -split '\s+',2)[0] }
    if (Compare-Object $ids @($rows | ForEach-Object { $_.id })) { throw 'Command listing differs' }
    [IO.File]::WriteAllText("$PSScriptRoot/$lang.json", (ConvertTo-Json -InputObject @($rows) -Depth 3) + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
}
