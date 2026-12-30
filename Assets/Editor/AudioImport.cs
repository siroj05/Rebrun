using UnityEditor;
using UnityEngine;

namespace Rts.Ui.Editors
{
    /// <summary>
    /// Import rules for Resources/Audio (built by Tools/suara/bangun_suara.py): battle one-shots stay compressed in
    /// memory as ADPCM (cheap to mix), short loops as PCM so they join without a gap, map ambience streams from disk.
    /// </summary>
    internal sealed class AudioImport : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Resources/Audio/")) return;
            string name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool bed = name.StartsWith("suasana_") || name.StartsWith("gemuruh_");
            bool loop = name.StartsWith("mesin_")
                || name.StartsWith("las_") || name is "pompa" or "ekstraktor" or "konverter" or "radar" or "inti" or "pabrik" or "pabrik_t2"
                || name.StartsWith("mg") || name.StartsWith("smg_") || name.StartsWith("gatling") || name.StartsWith("regu_otomatis") || name.StartsWith("senapan_elit");
            var importer = (AudioImporter)assetImporter;
            importer.forceToMono = false;
            importer.loadInBackground = !name.StartsWith("ui_") && !name.StartsWith("pilih_");
            var settings = importer.defaultSampleSettings;
            settings.loadType = bed ? AudioClipLoadType.Streaming : loop ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = bed ? AudioCompressionFormat.Vorbis : loop ? AudioCompressionFormat.PCM : AudioCompressionFormat.ADPCM;
            settings.quality = .62f;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
        }
    }
}
