# Hook PostToolUse (Edit|Write): formata o ficheiro que o Claude acabou de alterar.
#  - .cs                    -> dotnet format whitespace (regras do .editorconfig)
#  - frontend .js/.jsx/.css -> Prettier (regras do frontend/.prettierrc.json)
# Nunca bloqueia o Claude: se a formatação falhar, só mostra um aviso.

$ErrorActionPreference = 'Stop'
$raiz = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent

try {
    # O Claude Code envia os dados da ferramenta em JSON pelo stdin.
    $entrada = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $ficheiro = $entrada.tool_input.file_path
    if (-not $ficheiro -or -not (Test-Path -LiteralPath $ficheiro)) { exit 0 }
    $ficheiro = (Resolve-Path -LiteralPath $ficheiro).Path

    # Só ficheiros deste projeto; nunca migrações (geradas pelo EF) nem pastas de build.
    if (-not $ficheiro.StartsWith($raiz, [StringComparison]::OrdinalIgnoreCase)) { exit 0 }
    if ($ficheiro -match '\\(Migrations|node_modules|bin|obj|dist)\\') { exit 0 }

    # O processo do hook pode não ter o PATH atualizado (node/dotnet).
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
                [Environment]::GetEnvironmentVariable('Path', 'User')

    $ext = [IO.Path]::GetExtension($ficheiro).ToLowerInvariant()
    $frontend = Join-Path $raiz 'frontend'

    if ($ext -eq '.cs') {
        $saida = & dotnet format whitespace $raiz --folder --include $ficheiro -v q 2>&1
    }
    elseif (@('.js', '.jsx', '.css') -contains $ext -and
            $ficheiro.StartsWith($frontend + '\', [StringComparison]::OrdinalIgnoreCase)) {
        $prettier = Join-Path $frontend 'node_modules\prettier\bin\prettier.cjs'
        if (-not (Test-Path $prettier)) { exit 0 }
        $saida = & node $prettier --write --log-level warn $ficheiro 2>&1
    }
    else { exit 0 }

    if ($LASTEXITCODE -ne 0) {
        $nome = Split-Path $ficheiro -Leaf
        @{ systemMessage = "Formatação de $nome falhou: $($saida | Out-String)".Trim() } | ConvertTo-Json -Compress
    }
}
catch {
    @{ systemMessage = "Hook de formatação: $($_.Exception.Message)" } | ConvertTo-Json -Compress
}
exit 0
