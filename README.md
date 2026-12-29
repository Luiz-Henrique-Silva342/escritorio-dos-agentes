# Escritório dos Agentes

Um escritório em pixel art que fica na tela do Windows e mostra seus agentes de IA trabalhando. Cada personagem usa a marca da IA dele na blusa.

![O escritório em modo demonstração](docs/escritorio.png)

## Baixar

[**Baixar o instalador**](https://github.com/Luiz-Henrique-Silva342/escritorio-dos-agentes/releases/latest/download/EscritorioSetup.exe) para Windows de 64 bits, ou veja [todas as versões](https://github.com/Luiz-Henrique-Silva342/escritorio-dos-agentes/releases).

Ele instala só para o usuário atual, sem administrador. Como não tem assinatura digital, o SmartScreen pode avisar: clique em **Mais informações** e em **Executar assim mesmo**.

## O que ele mostra

- **O que estão fazendo:** Claude Code, Codex, opencode, Muse, Gemini CLI, Copilot CLI e Qwen Code.
- **Só que estão abertas:** outras 31 IAs, como Cursor, Grok, DeepSeek, Perplexity e Ollama. As de navegador são reconhecidas pelo título da aba que está à frente.

Nas configurações (engrenagem) você escolhe quais IAs e quais agentes aparecem.

## Chicote

Clique no botão do chicote e depois em um personagem. Ele leva um susto e trabalha acelerado por 15 segundos. É só brincadeira: **nada é enviado às IAs, e elas não ficam mais rápidas de verdade**. O botão direito guarda o chicote; o som pode ser desligado no menu do botão direito.

## Privacidade

O programa só lê registros locais, não os altera e não acessa a internet. Ele grava apenas as próprias preferências, em `%LOCALAPPDATA%\Escritorio\config.json`.

## Compilar

Precisa do Windows e do SDK do .NET 10.

```powershell
dotnet run --project src\Escritorio.App -- --demo
dotnet test tests\Escritorio.Tests
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

O último comando gera `dist\EscritorioSetup.exe`.

## Licença

[MIT](LICENSE). A licença vale para o código deste projeto, não para as marcas das IAs.

As marcas pertencem às respectivas empresas; este projeto não tem ligação com elas.
