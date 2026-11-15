using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Attrition
{
    /// <summary>
    /// Console: atsettings. View and change settings.xml in game.
    ///   atsettings                         list every setting
    ///   atsettings Preset LastStand        set an element's value attribute
    ///   atsettings Census dense 20         set a named attribute
    /// Changes are saved to settings.xml and reloaded at once; settings read at world start
    /// (spawn counts, regrowth delays...) take full effect on the next game start.
    /// </summary>
    public class ConsoleCmdAtSettings : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atsettings" };
        public override string getDescription() => "Attrition: list or change settings.xml (atsettings [Element] [attribute] value)";
        public override string getHelp() => "atsettings                    list every setting\natsettings Preset LastStand   set an element's value\natsettings Census dense 20    set a named attribute";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            string file = Path.Combine(AttritionMod.ModPath ?? "", "settings.xml");
            if (!File.Exists(file)) { c.Output("settings.xml not found at " + file); return; }
            XDocument doc = XDocument.Load(file);

            if (_params.Count == 0)
            {
                foreach (XElement e in doc.Root.Elements())
                {
                    string attrs = string.Join("  ", e.Attributes().Select(a => $"{a.Name}={a.Value}"));
                    string kids = string.Join("; ", e.Elements().Select(k => k.Name + " " + string.Join(" ", k.Attributes().Select(a => $"{a.Name}={a.Value}"))));
                    c.Output($"{e.Name,-22} {attrs}{(kids.Length > 0 ? "  [" + kids + "]" : "")}");
                }
                return;
            }

            XElement el = doc.Root.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, _params[0], System.StringComparison.OrdinalIgnoreCase));
            if (el == null) { c.Output($"No setting '{_params[0]}'. Type atsettings to list them."); return; }
            if (_params.Count < 2) { c.Output(getHelp()); return; }
            string attr = _params.Count >= 3 ? _params[1] : "value";
            string value = _params.Count >= 3 ? _params[2] : _params[1];
            if (el.Attribute(attr) == null) { c.Output($"{el.Name} has no '{attr}'. It has: {string.Join(", ", el.Attributes().Select(a => a.Name.LocalName))}"); return; }
            string old = el.Attribute(attr).Value;
            // Edit just that value in the text, so the file keeps its comments and layout.
            string text = File.ReadAllText(file);
            var tag = System.Text.RegularExpressions.Regex.Match(text, @"^\s*<" + el.Name.LocalName + @"\b[^>]*>", System.Text.RegularExpressions.RegexOptions.Multiline);
            if (!tag.Success) { c.Output("Couldn't find " + el.Name + " in settings.xml."); return; }
            string newTag = System.Text.RegularExpressions.Regex.Replace(tag.Value, @"(\b" + attr + @"\s*=\s*"")[^""]*("")",
                m => m.Groups[1].Value + System.Security.SecurityElement.Escape(value) + m.Groups[2].Value);
            File.WriteAllText(file, text.Substring(0, tag.Index) + newTag + text.Substring(tag.Index + tag.Length), new System.Text.UTF8Encoding(false));
            Settings.Load(AttritionMod.ModPath);
            c.Output($"{el.Name} {attr}: {old} -> {value}. Saved; some settings take full effect on the next game start.");
        }
    }
}
