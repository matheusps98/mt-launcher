/// Um serviço de jogos em nuvem, aberto dentro do launcher.
record Cloud(string Id, string Name, string About, string Url)
{
    public static readonly Cloud[] All =
    [
        new("xbox", "Xbox Cloud Gaming", "Os jogos rodam nos servidores da Microsoft e chegam pela internet, sem baixar nada.", "https://www.xbox.com/play"),
    ];
}
