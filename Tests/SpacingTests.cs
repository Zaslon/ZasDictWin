using System.Windows;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

public class SpacingTests
{
    // スタイルの Setter に書いた {v:Space} は、表示中の部品にも密度の切り替えがその場で届く。
    // 最小の高さは操作の範囲なので詰めない。
    [Fact]
    public void Compact_HalvesTheSpacingOfShownElementsButNotTheirMinHeight() => AppThread.Run(() =>
    {
        var state = FontScaleState.Instance;
        try
        {
            state.Density = Density.Standard;
            var card = new SquircleBorder { Style = (Style)Application.Current.FindResource("Card") };
            var button = new System.Windows.Controls.Button { Style = (Style)Application.Current.FindResource("PrimaryButton") };
            var standardPadding = button.Padding;
            var minHeight = button.MinHeight;
            Assert.Equal(new Thickness(20), card.Padding);

            state.Density = Density.Compact;
            Assert.Equal(new Thickness(10), card.Padding);
            Assert.True(button.Padding.Left < standardPadding.Left, $"{button.Padding}");
            Assert.Equal(minHeight, button.MinHeight);

            state.Density = Density.Standard;
            Assert.Equal(new Thickness(20), card.Padding);
        }
        finally { state.Density = Density.Standard; }
    });
}
