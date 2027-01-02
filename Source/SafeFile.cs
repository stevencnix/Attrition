using System;
using System.IO;
using System.Xml.Linq;

namespace Attrition
{
    /// <summary>
    /// World files a crash can't ruin. Written beside the old one and then swapped in, with the one before kept as .bak.
    /// One that can't be read is put aside as .broken, and the .bak is read instead.
    /// </summary>
    public static class SafeFile
    {
        public static void Save(XElement root, string file)
        {
            string tmp = file + ".tmp";
            new XDocument(root).Save(tmp);
            if (File.Exists(file)) File.Replace(tmp, file, file + ".bak");
            else File.Move(tmp, file);
        }

        public static bool Exists(string file) => File.Exists(file) || File.Exists(file + ".bak");

        /// <summary>The file's root, or its backup's. Throws if neither can be read.</summary>
        public static XElement Load(string file)
        {
            string bak = file + ".bak";
            if (File.Exists(file))
            {
                try { return XDocument.Load(file).Root; }
                catch (Exception e)
                {
                    Log.Error("[Attrition] Can't read " + file + ": " + e.Message + ". It's kept as .broken; trying the backup.");
                    // Out of the way, or the next save would make it the backup.
                    string broken = file + ".broken";
                    if (File.Exists(broken)) File.Delete(broken);
                    File.Move(file, broken);
                    if (!File.Exists(bak)) throw;
                }
            }
            XElement root = XDocument.Load(bak).Root;
            Log.Warning("[Attrition] Read the backup " + bak);
            return root;
        }
    }
}
