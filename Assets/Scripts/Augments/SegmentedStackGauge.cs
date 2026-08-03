using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class SegmentedStackGauge : MonoBehaviour
{
    public enum Direction
    {
        Horizontal,
        Vertical,
    }

    sealed class SegmentVisual
    {
        public Image Base;
        public Image Highlight;
    }

    readonly List<SegmentVisual> segments = new();

    Direction direction;
    float gap;
    float fixedSegmentSize;

    public void Configure(
        Direction gaugeDirection,
        float segmentGap,
        float fixedSize = 0f)
    {
        direction = gaugeDirection;
        gap = Mathf.Max(0f, segmentGap);
        fixedSegmentSize = Mathf.Max(0f, fixedSize);
    }

    public void SetValue(int current, int maximum, Color fillColor)
    {
        maximum = Mathf.Max(1, maximum);
        EnsureSegments(maximum);
        current = Mathf.Clamp(current, 0, maximum);

        Color emptyColor = new(0.012f, 0.01f, 0.012f, 0.96f);
        for (int index = 0; index < segments.Count; index++)
        {
            SegmentVisual segment = segments[index];
            bool used = index < maximum;
            segment.Base.gameObject.SetActive(used);
            if (!used)
                continue;

            bool filled = index < current;
            segment.Base.color = filled
                ? new Color(
                    fillColor.r,
                    fillColor.g,
                    fillColor.b,
                    0.96f)
                : emptyColor;
            segment.Highlight.gameObject.SetActive(filled);
            if (filled)
            {
                segment.Highlight.color = Color.Lerp(
                    new Color(fillColor.r, fillColor.g, fillColor.b, 0.9f),
                    Color.white,
                    0.38f);
            }
            PositionSegment(segment.Base.rectTransform, index, maximum);
        }
    }

    void EnsureSegments(int count)
    {
        while (segments.Count < count)
        {
            GameObject segmentObject = new(
                $"Segment_{segments.Count + 1}",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));
            segmentObject.transform.SetParent(transform, false);
            Image image = segmentObject.GetComponent<Image>();
            image.raycastTarget = false;
            Outline outline = segmentObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.26f, 0.23f, 0.22f, 0.9f);
            outline.effectDistance = new Vector2(1f, -1f);

            GameObject highlightObject = new(
                "Highlight",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));
            highlightObject.transform.SetParent(segmentObject.transform, false);
            Image highlight = highlightObject.GetComponent<Image>();
            highlight.raycastTarget = false;
            RectTransform highlightRect = highlight.rectTransform;
            highlightRect.anchorMin = new Vector2(0.08f, 0.68f);
            highlightRect.anchorMax = new Vector2(0.92f, 0.92f);
            highlightRect.offsetMin = Vector2.zero;
            highlightRect.offsetMax = Vector2.zero;

            segments.Add(new SegmentVisual
            {
                Base = image,
                Highlight = highlight,
            });
        }
    }

    void PositionSegment(RectTransform rect, int index, int count)
    {
        float start = index / (float)count;
        float end = (index + 1f) / count;
        float halfGap = gap * 0.5f;

        if (direction == Direction.Horizontal)
        {
            rect.anchorMin = new Vector2(start, 0f);
            rect.anchorMax = new Vector2(end, 1f);
            rect.offsetMin = new Vector2(halfGap, 0f);
            rect.offsetMax = new Vector2(-halfGap, 0f);
        }
        else
        {
            if (fixedSegmentSize > 0f)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.anchoredPosition = new Vector2(
                    0f,
                    index * (fixedSegmentSize + gap));
                rect.sizeDelta = new Vector2(0f, fixedSegmentSize);
                return;
            }

            float gaugeHeight = ((RectTransform)transform).rect.height;
            float segmentHeight = Mathf.Max(
                0f,
                (gaugeHeight - gap * (count - 1)) / count);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(
                0f,
                index * (segmentHeight + gap));
            rect.sizeDelta = new Vector2(0f, segmentHeight);
            return;
        }

        rect.pivot = new Vector2(0.5f, 0.5f);
    }
}
