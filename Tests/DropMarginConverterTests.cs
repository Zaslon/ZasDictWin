using System.Globalization;
using System.Windows;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

public class DropMarginConverterTests
{
    private static object? Convert(SplitPreview? preview, bool isDropTarget)
        => new DropMarginConverter().Convert(
            new object[] { 400.0, 300.0, preview!, isDropTarget }, typeof(object), null, CultureInfo.InvariantCulture);

    [Fact]
    public void DropTarget_CoversWholeLeaf()
        => Assert.Equal(new Thickness(0), Convert(null, true));

    [Fact]
    public void SplitPreview_CoversOnlyTheNewSide()
    {
        Assert.Equal(new Thickness(0, 0, 200, 0), Convert(new SplitPreview(DockAxis.Columns, 0.5, false), false));
        Assert.Equal(new Thickness(0, 150, 0, 0), Convert(new SplitPreview(DockAxis.Rows, 0.5, true), false));
    }

    [Fact]
    public void Neither_HidesIndicator()
        => Assert.Null(Convert(null, false));
}
