using UnityEngine;
namespace DCL.Surgery
{
    public sealed class InstrumentVisualBridge : MonoBehaviour
    {
        public GameObject[] tools;
        public void MoveTip(Vector3 point,int selected)
        {if(tools==null||selected<0||selected>=tools.Length||tools[selected]==null)return;var active=tools[selected].transform;var tip=active.Find("WorkingTip");active.position+=point-(tip!=null?tip.position:active.position);}
        public void Select(int selected){if(tools==null)return;for(int i=0;i<tools.Length;i++)if(tools[i])tools[i].SetActive(i==selected);}
    }
}
