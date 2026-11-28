using System.Globalization;

namespace FolderTiles;

/// <summary>
/// The emoji offered in the button dialog's picker, in sections. They are written as run-together strings and split into
/// whole emoji (an emoji can be several characters long) when asked for. The Windows emoji panel isn't relied on: it
/// doesn't appear over every kind of window, and this list needs no keyboard shortcut.
/// </summary>
internal static class EmojiSets
{
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Emoji)> Sections { get; } =
    [
        Section("Faces", "😀😃😄😁😆😅😂🤣😊😇🙂😉😍🥰😘😋😛😜🤪😎🤓🥳😏😒😞😔😟😕🙁😣😖😫😩🥺😢😭😤😠😡🤬🤯😳🥵🥶😱😨😰😥😓🤗🤔🤭🤫😶😐😑😬🙄😯😴🤤😷🤒🤕🤢🤮🤧😈👿💀👻👽🤖💩"),
        Section("People and hands", "👍👎👌✌🤞🤟🤘👈👉👆👇☝✋🤚🖐👋🤙💪🙏✍👏🙌👐🤝👀👂👃🧠👶🧑👨👩👴👵"),
        Section("Animals and nature", "🐶🐱🐭🐹🐰🦊🐻🐼🐨🐯🦁🐮🐷🐸🐵🐔🐧🐦🦆🦉🦄🐝🦋🐌🐞🐢🐍🐙🐠🐬🐳🦈🌵🌲🌳🌴🌱🍀🍁🌸🌹🌻🌼🔥🌈☀🌙⭐☁⛈❄💧🌊"),
        Section("Food and drink", "🍎🍌🍇🍓🍒🍑🍍🥭🥝🍅🥑🥕🌽🍞🧀🍔🍟🍕🌭🌮🍣🍜🍩🍪🎂🍫🍿☕🍵🍺🍷🥂"),
        Section("Activities and travel", "⚽🏀🏈⚾🎾🏐🎱🏓🎮🎲🎯🎳🎤🎧🎸🎹🎬🎨🏆🥇🚗🚕🚌🚀✈🚲🏠🏢🏫🏥🏝🗺"),
        Section("Objects and symbols", "💻🖥⌨🖱📱☎📷📺📻⏰⌛💡🔋🔌💰💳📦📁📂📄📝📌📎✂🔒🔑🔨🔧⚙🔍📅📧🔔🎁❤💙💚💛🧡💜🖤💯✅❌⚠❓❗➕➖✔🚩🏁"),
    ];

    private static (string, IReadOnlyList<string>) Section(string name, string run)
    {
        var emoji = new List<string>();
        var elements = StringInfo.GetTextElementEnumerator(run);
        while (elements.MoveNext()) emoji.Add(elements.GetTextElement());
        return (name, emoji);
    }
}
