using System;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    public enum GameOverRetryChoice
    {
        CurrentDay,
        PreviousDay,
        FromBeginning
    }

    internal sealed class GameOverRetryButtons
    {
        private readonly Button currentDayButton;
        private readonly Button previousDayButton;
        private readonly Button fromBeginningButton;
        private Action<GameOverRetryChoice> onRetry;

        internal RectTransform Root { get; }

        internal GameOverRetryButtons(Transform parent, Font font, int fontSize)
        {
            GameObject row = new GameObject("GameOverRetryOptions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            Root = row.GetComponent<RectTransform>();
            Root.SetParent(parent, false);
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;

            font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            currentDayButton = CreateButton(
                "RetryCurrentDayButton", "이 일차 다시 시작", font, fontSize,
                new Color(0.12f, 0.43f, 0.39f), GameOverRetryChoice.CurrentDay);
            previousDayButton = CreateButton(
                "RetryPreviousDayButton", "이전 일차부터 시작", font, fontSize,
                new Color(0.20f, 0.36f, 0.56f), GameOverRetryChoice.PreviousDay);
            fromBeginningButton = CreateButton(
                "RetryFromBeginningButton", "처음부터 시작", font, fontSize,
                new Color(0.24f, 0.30f, 0.39f), GameOverRetryChoice.FromBeginning);
        }

        internal void Configure(bool canRetryCurrent, bool canRetryPrevious, Action<GameOverRetryChoice> callback)
        {
            onRetry = callback;
            SetInteractable(currentDayButton, canRetryCurrent);
            SetInteractable(previousDayButton, canRetryPrevious);
            SetInteractable(fromBeginningButton, callback != null);
            Root.gameObject.SetActive(callback != null);
        }

        private Button CreateButton(string name, string label, Font font, int fontSize, Color background, GameOverRetryChoice choice)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            obj.transform.SetParent(Root, false);
            var image = obj.GetComponent<Image>();
            image.color = background;
            var button = obj.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() =>
            {
                if (Root.gameObject.activeInHierarchy && button.interactable)
                {
                    onRetry?.Invoke(choice);
                }
            });

            var text = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.transform.SetParent(obj.transform, false);
            text.font = font;
            text.fontSize = fontSize;
            text.text = label;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            var rect = text.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6f, 2f);
            rect.offsetMax = new Vector2(-6f, -2f);
            return button;
        }

        private static void SetInteractable(Button button, bool enabled)
        {
            button.interactable = enabled;
            button.GetComponentInChildren<Text>(true).color = enabled
                ? Color.white
                : new Color(0.67f, 0.72f, 0.79f);
        }
    }
}
