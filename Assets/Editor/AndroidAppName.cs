#if UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;

/// <summary>
/// 휴대폰에 보이는 앱 이름을 정한다 (v1.4.3 1번). 한국어는 "우리의 주사위 여행", 그 밖에는 "Our Dice Trip".
///
/// Player Settings의 Product Name을 바꾸면 Windows의 저장 위치가 바뀌어 게스트 계정과 설정이 사라지므로,
/// 안드로이드 빌드가 만든 Gradle 프로젝트의 app_name만 빌드 직전에 바꾼다.
/// </summary>
public class AndroidAppName : IPostGenerateGradleAndroidProject
{
    private const string DefaultName = "Our Dice Trip";
    private const string KoreanName = "우리의 주사위 여행";

    public int callbackOrder => 0;

    // path는 unityLibrary 폴더다. 앱 이름은 그 옆의 launcher 모듈에 있다
    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string res = Path.Combine(path, "..", "launcher", "src", "main", "res");
        SetName(Path.Combine(res, "values"), DefaultName);
        SetName(Path.Combine(res, "values-ko"), KoreanName);
    }

    private static void SetName(string folder, string appName)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "strings.xml");

        var xml = new XmlDocument();
        if (File.Exists(file)) xml.Load(file);
        else xml.LoadXml("<?xml version=\"1.0\" encoding=\"utf-8\"?><resources />");

        XmlNode node = xml.DocumentElement.SelectSingleNode("string[@name='app_name']");
        if (node == null)
        {
            XmlElement element = xml.CreateElement("string");
            element.SetAttribute("name", "app_name");
            node = xml.DocumentElement.AppendChild(element);
        }
        node.InnerText = appName;
        xml.Save(file);
    }
}
#endif