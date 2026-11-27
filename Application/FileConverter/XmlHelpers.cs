// <copyright file="XmlHelpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    public class XmlHelpers
    {
        public static void LoadFromFile<T>(string root, string path, out T deserializedObject)
        {
            FileConverterExtension.XmlHelpers.LoadFromFile(root, path, out deserializedObject);

            if (deserializedObject is IXmlSerializable xmlSerializableObject)
            {
                xmlSerializableObject.OnDeserializationComplete();
            }
        }
        
        public static bool SaveToFile<T>(string root, string path, T objectToSerialize)
        {
            try
            {
                FileConverterExtension.XmlHelpers.SaveToFile(root, path, objectToSerialize);
                return true;
            }
            catch (System.Exception exception)
            {
                Diagnostics.Debug.LogError("Fail to save asset of type '" + typeof(T) + "'. The following exception was raised:\n " + exception.Message);
                return false;
            }
        }
    }
}