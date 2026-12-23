#if UNITY_EDITOR
using System;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public interface IGraphNavigation
    {
        bool PingNode(long id);
        Button CreateNodeLink(long id, string missingMessage = null);
    }

    public interface IGraphWorkspace
    {
        GraphEditDocument EditDocument { get; }
        IGraphNavigation Navigation { get; }
        IGraphAsset GraphAsset { get; }
        IGraphOwner GraphOwner { get; }
    }

    internal interface IGraphPanelHost
    {
        GraphPanelController.ExtraPage AddPage(string id, string title, string icon, bool right, Action<VisualElement> draw);
        void OpenPage(GraphPanelController.ExtraPage page, bool right);
    }
}
#endif
