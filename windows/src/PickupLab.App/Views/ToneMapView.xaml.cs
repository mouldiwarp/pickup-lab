using System.Windows.Controls;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class ToneMapView : UserControl
{
    public ToneMapView()
    {
        InitializeComponent();
        Chart.PointClicked += (_, id) => (DataContext as ToneMapViewModel)?.App.OpenPickup(id);
    }
}
