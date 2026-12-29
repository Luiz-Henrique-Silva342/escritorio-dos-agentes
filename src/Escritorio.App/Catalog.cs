namespace Escritorio;

public enum Brand
{
    Claude, ChatGpt, Opencode, Muse,
    Gemini, Copilot, Qwen,
    Cursor, Windsurf, Antigravity, Kiro, Trae, Replit, Cline, Aider, Amp, Droid, Goose, Crush, Devin, Lovable, Bolt, V0,
    Grok, DeepSeek, Perplexity, Mistral, Kimi, Zai, MiniMax, Manus, Poe, NotebookLm, HuggingChat, CharacterAi,
    Ollama, LmStudio, Jan,
}

/// <summary>Uma IA conhecida: a camiseta e como perceber que ela está aberta.</summary>
record BrandInfo(Brand Id, string Name, uint Shirt, uint Ink, uint Ink2, string[] Logo)
{
    /// <summary>true quando há registros locais que contam o que o agente está fazendo; senão, só se sabe que está aberta.</summary>
    public bool Activity { get; init; }
    /// <summary>Nomes de processo, sem .exe.</summary>
    public string[] Processes { get; init; } = [];
    /// <summary>Trecho do caminho do script, para ferramentas que rodam dentro do node ou do bun.</summary>
    public string[] Scripts { get; init; } = [];
    /// <summary>Nome da IA no título da aba do navegador. Palavras comuns (Bolt, Vibe...) ficam de fora: outros sites também usam.</summary>
    public string[] Titles { get; init; } = [];
}

/// <summary>Para reconhecer uma IA nova, basta uma entrada aqui (e o nome dela no enum).</summary>
static class Catalog
{
    static BrandInfo B(Brand id, string name, uint shirt, uint ink, uint ink2, params string[] logo) => new(id, name, shirt, ink, ink2, logo);

    public static readonly BrandInfo[] All =
    [
        // ---- com atividade
        B(Brand.Claude, "Claude", 0xD97757, 0xFFF4E6, 0, "...1...", ".1.1.1.", "..111..", "1111111", "..111..", ".1.1.1.", "...1...")
            with { Activity = true, Processes = ["claude"], Titles = ["Claude"] },
        B(Brand.ChatGpt, "ChatGPT / Codex", 0x10A37F, 0xFFFFFF, 0, "..111..", ".1..11.", "1.11..1", "1.1.1.1", "1..11.1", ".11..1.", "..111..")
            with { Activity = true, Processes = ["ChatGPT", "codex"], Titles = ["ChatGPT", "Codex"] },
        B(Brand.Opencode, "opencode", 0x26232B, 0xF5F1F0, 0x8A8587, ".11111.", ".1...1.", ".1...1.", ".12221.", ".12221.", ".12221.", ".11111.")
            with { Activity = true, Processes = ["opencode"], Scripts = ["/opencode-ai/"] },
        B(Brand.Muse, "Muse / Meta AI", 0xFFFFFF, 0x0866FF, 0, ".......", ".1...1.", "1.1.1.1", "1.1.1.1", "1..1..1", "1..1..1", ".......")
            with { Activity = true, Processes = ["Muse.Root", "Muse"], Titles = ["Meta AI"] },
        B(Brand.Gemini, "Gemini", 0xEAF1FF, 0x3B78F0, 0x9168C0, "...1...", "...1...", "..111..", "1112222", "..222..", "...2...", "...2...")
            with { Activity = true, Processes = ["gemini"], Scripts = ["/gemini-cli/"], Titles = ["Google Gemini", "Gemini"] },
        B(Brand.Copilot, "Copilot", 0x24292F, 0xFFFFFF, 0x3FB950, "..1.1..", ".11.11.", ".1.1.1.", "1111111", "1.2.2.1", "1.2.2.1", ".11111.")
            with { Activity = true, Processes = ["copilot", "mscopilot", "M365Copilot"], Scripts = ["/@github/copilot"], Titles = ["Microsoft Copilot", "Copilot", "GitHub Copilot"] },
        B(Brand.Qwen, "Qwen", 0x615CED, 0xFFFFFF, 0, "..11...", ".1.111.", "1.1...1", "1..1..1", "1...1.1", ".111.1.", "...11..")
            with { Activity = true, Processes = ["qwen"], Scripts = ["/@qwen-code/"], Titles = ["Qwen", "Qwen Chat", "Qwen Studio"] },

        // ---- para programar
        B(Brand.Cursor, "Cursor", 0x14120B, 0xEDECEC, 0x8C8A84, "...1...", ".11111.", "1111111", "2211111", "2221121", "2221221", ".22122.")
            with { Processes = ["Cursor", "cursor-agent"], Titles = ["Cursor"] },
        B(Brand.Windsurf, "Windsurf", 0x0B2B26, 0x34E8BB, 0, ".......", "11..11.", "1.1.1.1", "..1.1..", "..1.1..", "..11.11", ".......")
            with { Processes = ["Windsurf"], Titles = ["Windsurf"] },
        B(Brand.Antigravity, "Antigravity", 0xFFFFFF, 0x4285F4, 0xEA4335, "...1...", "..111..", "..1.1..", ".11.11.", ".1...1.", "12...21", "2.....2")
            with { Processes = ["Antigravity"], Titles = ["Antigravity"] },
        B(Brand.Kiro, "Kiro", 0x9046FF, 0xFFFFFF, 0x2A1052, "..111..", ".11111.", ".12121.", ".12121.", ".11111.", "111111.", ".1.1.1.")
            with { Processes = ["Kiro", "kiro-cli"], Titles = ["Kiro"] },
        B(Brand.Trae, "Trae", 0x171A1F, 0x32F08C, 0, ".......", "1111111", "1.....1", "1.1.1.1", "1.....1", ".111111", ".......")
            with { Processes = ["Trae"], Titles = ["Trae", "TRAE"] },
        B(Brand.Replit, "Replit", 0xF26207, 0xFFFFFF, 0, ".111...", ".111...", ".111...", "....111", ".111...", ".111...", ".111...")
            with { Processes = ["Replit"], Titles = ["Replit"] },
        B(Brand.Cline, "Cline", 0xF3F0FF, 0x3A2F6B, 0, "...1...", ".11111.", ".1.1.1.", "11.1.11", ".1.1.1.", ".11111.", ".......")
            with { Processes = ["cline"], Scripts = ["/node_modules/cline/"] },
        B(Brand.Aider, "Aider", 0x1B2B1B, 0x14E014, 0, ".......", "1......", ".1.....", "..1....", ".1.....", "1..1111", ".......")
            with { Processes = ["aider"] },
        B(Brand.Amp, "Amp", 0xF34E3F, 0xFFFFFF, 0, "11111..", "....1..", "1111.1.", "...1.1.", "11.1.1.", "1.1..1.", "1......")
            with { Processes = ["amp"], Scripts = ["/@sourcegraph/amp/", "/@ampcode/"] },
        B(Brand.Droid, "Droid (Factory)", 0x1A1A1A, 0xEF6F2E, 0, "...1...", ".1.1.1.", "..1.1..", "11...11", "..1.1..", ".1.1.1.", "...1...")
            with { Processes = ["droid"] },
        B(Brand.Goose, "Goose", 0xF4F4F4, 0x202020, 0xE8912D, "..11...", ".11122.", "..11...", "..1..1.", "..11111", "..1111.", "...2.2.")
            with { Processes = ["goose", "goosed"] },
        B(Brand.Crush, "Crush", 0x6B50FF, 0xFF60FF, 0, ".......", ".11.11.", "1111111", "1111111", ".11111.", "..111..", "...1...")
            with { Processes = ["crush"], Scripts = ["/@charmland/crush/"] },
        B(Brand.Devin, "Devin", 0xE9F3F1, 0x1F8A7A, 0, "..1....", ".111.1.", "..1.111", "..1..1.", "..1.111", ".111.1.", "..1....")
            with { Processes = ["Devin"], Titles = ["Devin"] },
        B(Brand.Lovable, "Lovable", 0xFFF1EC, 0xFF4F6D, 0xFF9A3D, ".......", ".11.22.", "1111222", "1111222", ".11122.", "..112..", "...1...")
            with { Processes = ["Lovable"], Titles = ["Lovable"] },
        B(Brand.Bolt, "Bolt", 0x1488FC, 0xFFFFFF, 0, "....1..", "...11..", "..11...", ".11111.", "...11..", "..11...", "..1....")
            with { Titles = ["bolt.new", "Bolt.new"] },
        B(Brand.V0, "v0", 0x000000, 0xFFFFFF, 0, ".......", "....111", "1.1.1.1", "1.1.1.1", "1.1.1.1", ".1..111", ".......")
            with { Titles = ["v0", "v0 by Vercel"] },

        // ---- para conversar
        B(Brand.Grok, "Grok", 0x0A0A0A, 0xFFFFFF, 0, "..111.1", ".1...1.", "1...1.1", "1..1..1", "1.1...1", ".1...1.", "1.111..")
            with { Processes = ["Grok"], Titles = ["Grok"] },
        B(Brand.DeepSeek, "DeepSeek", 0x4D6BFE, 0xFFFFFF, 0, ".....1.", "....111", ".111.1.", "11111..", "1.1111.", "11111..", ".111.1.")
            with { Processes = ["DeepSeek"], Titles = ["DeepSeek"] },
        B(Brand.Perplexity, "Perplexity / Comet", 0x1F6F78, 0xFFFFFF, 0, ".1.1.1.", ".11111.", "1..1..1", "1.111.1", "11.1.11", ".1.1.1.", "...1...")
            with { Processes = ["Perplexity", "comet"], Titles = ["Perplexity", "Perplexity AI"] },
        B(Brand.Mistral, "Mistral / Le Chat", 0x1E1410, 0xFFAF00, 0xFA500F, ".......", "1.....1", "11...11", "1111111", "2.2.2.2", "2.....2", ".......")
            with { Processes = ["vibe"], Titles = ["Le Chat", "Mistral AI", "Mistral"] },
        B(Brand.Kimi, "Kimi", 0x16181D, 0xFFFFFF, 0x1783FF, ".....2.", ".1..1..", ".1.1...", ".11....", ".1.1...", ".1..1..", ".......")
            with { Processes = ["kimi"], Titles = ["Kimi", "Kimi AI"] },
        B(Brand.Zai, "Z.ai (GLM)", 0x2D2D2D, 0xFFFFFF, 0, ".......", ".11111.", "....1..", "...1...", "..1....", ".11111.", ".......")
            with { Processes = ["ZCode"], Titles = ["Z.ai"] },
        B(Brand.MiniMax, "MiniMax", 0xF23F5D, 0xFFFFFF, 0, ".......", "..1....", "..1.1..", "1.1.1.1", "1.1.1.1", "1.1.1..", "....1..")
            with { Processes = ["MiniMax", "MiniMax Agent"], Titles = ["MiniMax", "MiniMax Agent"] },
        B(Brand.Manus, "Manus", 0xF8F8F7, 0x34322D, 0, "..1.1..", "1.1.1..", "1.1.1.1", "1111111", "1111111", ".11111.", "..111..")
            with { Processes = ["Manus"], Titles = ["Manus"] },
        B(Brand.Poe, "Poe", 0x5D5CDE, 0xFFFFFF, 0, ".......", ".11111.", "1.....1", "1.1.1.1", "1.....1", ".11111.", "..1....")
            with { Processes = ["Poe"], Titles = ["Poe"] },
        B(Brand.NotebookLm, "NotebookLM", 0xFFFFFF, 0x202124, 0, ".......", "..111..", ".1...1.", "1..1..1", "1.1.1.1", "1.1.1.1", ".......")
            with { Titles = ["NotebookLM"] },
        B(Brand.HuggingChat, "HuggingChat", 0xFFD21E, 0x3A2A10, 0xFF6B4A, ".......", ".1...1.", ".1...1.", ".......", "1.111.1", "11.2.11", ".1...1.")
            with { Titles = ["HuggingChat"] },
        B(Brand.CharacterAi, "Character.AI", 0x202024, 0xFFFFFF, 0, ".......", ".11..1.", "1...1.1", "1...111", "1...1.1", ".11.1.1", ".......")
            with { Titles = ["character.ai", "Character.AI"] },

        // ---- que rodam no próprio PC
        B(Brand.Ollama, "Ollama", 0xFFFFFF, 0x1A1A1A, 0, ".1...1.", ".1...1.", ".11111.", "1.1.1.1", "1..1..1", "1.....1", ".11111.")
            with { Processes = ["ollama", "ollama app"] },
        B(Brand.LmStudio, "LM Studio", 0x5B4BDB, 0xFFFFFF, 0xB9B0FF, "11111..", ".22222.", "..11111", ".22222.", "11111..", ".22222.", "..11111")
            with { Processes = ["LM Studio"] },
        B(Brand.Jan, "Jan", 0xFFE08A, 0x2B2B2B, 0, ".......", "....1..", "....1..", "....1..", ".1..1..", "..11...", ".......")
            with { Processes = ["Jan"] },
    ];

    static readonly Dictionary<Brand, BrandInfo> ById = All.ToDictionary(b => b.Id);
    public static BrandInfo Get(Brand b) => ById[b];
}
