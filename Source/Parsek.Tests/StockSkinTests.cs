using System;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The copied look of stock's dialogs (multiplayer R4-09), as far as it runs without the game.</summary>
    public class StockSkinTests
    {
        private static T Blank<T>()
        {
            return (T)FormatterServices.GetUninitializedObject(typeof(T));
        }

        private static UISkinDef Whole()
        {
            Func<UIStyle> style = () => new UIStyle { normal = new UIStyleState { background = Blank<Sprite>() } };
            return new UISkinDef
            {
                window = style(), box = style(), button = style(), label = style(), textField = style(), toggle = style(),
                verticalScrollbar = style(), verticalScrollbarThumb = style(),
            };
        }

        [Fact]
        public void AWholeSkinHasNoMissingPiece()
        {
            Assert.Null(StockSkin.MissingPiece(Whole()));
        }

        [Fact]
        public void AMissingPieceIsNamed()
        {
            Assert.Equal("no skin", StockSkin.MissingPiece(null));
            UISkinDef skin = Whole();
            skin.button.normal.background = null;
            Assert.Equal("no picture for button", StockSkin.MissingPiece(skin));
            skin = Whole();
            skin.window.normal = null;
            Assert.Equal("no picture for window", StockSkin.MissingPiece(skin));
            skin = Whole();
            skin.label = null;
            Assert.Equal("no style label", StockSkin.MissingPiece(skin));
            skin = Whole();
            skin.toggle = null;
            Assert.Equal("no style toggle", StockSkin.MissingPiece(skin));
            skin = Whole();
            skin.label.normal.background = null; // plain text has no picture
            Assert.Null(StockSkin.MissingPiece(skin));
        }

        [Fact]
        public void EachStyleIsListedOnce()
        {
            string[] names = StockSkin.Styles.Select(p => p.Name).ToArray();
            Assert.Equal(names.Distinct(), names);
        }

        [Fact]
        public void TheSkinIsPutBack_AlsoWhenTheDrawingThrows()
        {
            GUISkin before = Blank<GUISkin>(), stock = Blank<GUISkin>(), worn = before, seen = null;
            StockSkin.Under(stock, () => worn, s => worn = s, () => seen = worn);
            Assert.Same(stock, seen);
            Assert.Same(before, worn);
            // Unity ends a window's layout pass with an exception of its own (ExitGUIException).
            Assert.Throws<InvalidOperationException>(() =>
                StockSkin.Under(stock, () => worn, s => worn = s, () => { throw new InvalidOperationException(); }));
            Assert.Same(before, worn);
        }

        [Fact]
        public void AWindowIsSolid_AndItsCornersStayClear()
        {
            var pixels = new[] { default(Color), new Color(0.1f, 0.2f, 0.3f, 0.4f), new Color(0.1f, 0.2f, 0.3f, 0.8f), new Color(1f, 1f, 1f, 1f) };
            StockSkin.MakeSolid(pixels, 0.8f);
            Assert.Equal(new[] { 0f, 0.5f, 1f, 1f }, pixels.Select(p => p.a));
            Assert.Equal(0.2f, pixels[2].g);
            StockSkin.MakeSolid(pixels, 0f);
            Assert.All(pixels, p => Assert.Equal(1f, p.a));
        }

        [Fact]
        public void TheCheckMarkIsLaidOverTheBox()
        {
            Color box = new Color(0.2f, 0.2f, 0.2f, 1f), mark = new Color(0f, 1f, 0f, 1f);
            Color[] laid = StockSkin.Laid(new[] { mark, default(Color), new Color(1f, 1f, 1f, 0.5f), default(Color) },
                new[] { box, box, new Color(0f, 0f, 0f, 1f), default(Color) });
            Assert.Equal(mark, laid[0]);
            Assert.Equal(box, laid[1]);
            Assert.Equal(new Color(0.5f, 0.5f, 0.5f, 1f), laid[2]);
            Assert.Equal(default(Color), laid[3]);
        }
    }
}
