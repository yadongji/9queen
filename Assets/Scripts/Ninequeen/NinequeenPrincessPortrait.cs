using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    public enum PrincessExpression { Neutral, Smug, Annoyed, Battle, Shy, Cry }

    [DisallowMultipleComponent]
    public sealed class NinequeenPrincessPortrait : MonoBehaviour
    {
        [SerializeField] private Image portraitImage;
        [SerializeField] private Sprite fallback;
        [SerializeField] private Sprite neutral;
        [SerializeField] private Sprite smug;
        [SerializeField] private Sprite annoyed;
        [SerializeField] private Sprite battle;
        [SerializeField] private Sprite shy;
        [SerializeField] private Sprite cry;
        private bool initialized;
        public PrincessExpression Expression { get; private set; }
        public Sprite DisplayedSprite => portraitImage != null ? portraitImage.sprite : null;
        public bool UsesPlaceholder { get; private set; }

        public void Show(PrincessExpression expression)
        {
            if (initialized && !UsesPlaceholder && expression == Expression) return;
            initialized = true;
            UsesPlaceholder = false;
            Expression = expression;
            Sprite image = expression switch
            {
                PrincessExpression.Smug => smug,
                PrincessExpression.Annoyed => annoyed,
                PrincessExpression.Battle => battle,
                PrincessExpression.Shy => shy,
                PrincessExpression.Cry => cry,
                _ => neutral
            };
            portraitImage.sprite = image != null ? image : neutral != null ? neutral : fallback;
            portraitImage.color = image != null ? Color.white : expression switch
            {
                PrincessExpression.Smug => new Color(1f, .91f, .67f),
                PrincessExpression.Annoyed => new Color(1f, .72f, .72f),
                PrincessExpression.Cry => new Color(.77f, .81f, 1f),
                _ => Color.white
            };
        }

        public void ShowPlaceholder(PrincessExpression expression, Sprite symbol, Color theme)
        {
            Color tint = expression switch
            {
                PrincessExpression.Annoyed => Color.Lerp(theme, new Color(1f, .35f, .32f), .65f),
                PrincessExpression.Cry => Color.Lerp(theme, new Color(.67f, .63f, .88f), .5f),
                PrincessExpression.Smug => Color.Lerp(theme, new Color(1f, .9f, .53f), .3f),
                _ => theme
            };
            if (initialized && UsesPlaceholder && Expression == expression && portraitImage.sprite == symbol && portraitImage.color == tint) return;
            initialized = true;
            UsesPlaceholder = true;
            Expression = expression;
            portraitImage.sprite = symbol;
            portraitImage.color = tint;
        }

#if UNITY_EDITOR
        public void Author(Image image, Sprite placeholder)
        {
            portraitImage = image;
            fallback = placeholder;
            initialized = false;
            Show(PrincessExpression.Neutral);
        }

        public void AuthorExpressions(Sprite neutralSprite, Sprite smugSprite, Sprite annoyedSprite,
            Sprite battleSprite, Sprite shySprite, Sprite crySprite)
        {
            neutral = neutralSprite;
            smug = smugSprite;
            annoyed = annoyedSprite;
            battle = battleSprite;
            shy = shySprite;
            cry = crySprite;
            fallback = neutralSprite;
            initialized = false;
            Show(PrincessExpression.Neutral);
        }
#endif
    }
}
