using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using DynamicIsland.Core;

namespace DynamicIsland.Views;

public partial class ReminderDialog : Window
{
    public ReminderDialog()
    {
        InitializeComponent();
        RepeatBox.ItemsSource = SettingsViewModel.RepeatChoices;
        RepeatBox.SelectedValue = RepeatMode.None;
        var start = DateTime.Now.AddMinutes(30);
        start = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute / 5 * 5, 0);
        DateBox.SelectedDate = start.Date;
        TimeBox.Text = start.ToString("HH:mm", CultureInfo.InvariantCulture);
        Loaded += (_, _) => { TitleBox.Focus(); Activate(); };
    }

    public string ReminderTitle { get; private set; } = "";
    public DateTime ReminderAt { get; private set; }
    public RepeatMode ReminderRepeat { get; private set; }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        DateTime t;
        if (fe.Tag as string == "tomorrow") t = DateTime.Today.AddDays(1).AddHours(7);
        else t = DateTime.Now.AddMinutes(int.Parse((string)fe.Tag, CultureInfo.InvariantCulture));
        DateBox.SelectedDate = t.Date;
        TimeBox.Text = t.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!DateBox.SelectedDate.HasValue || !ReminderEdit.TryParseTime(TimeBox.Text, out var time))
        {
            ErrorText.Text = L.T("Isi tanggal dan jam dengan benar (contoh jam: 07:30).");
            return;
        }
        var at = DateBox.SelectedDate.Value.Date + time;
        var repeat = RepeatBox.SelectedValue is RepeatMode m ? m : RepeatMode.None;
        if (repeat == RepeatMode.None && at <= DateTime.Now)
        {
            ErrorText.Text = L.T("Waktunya sudah lewat. Pilih waktu yang akan datang.");
            return;
        }
        ReminderTitle = string.IsNullOrWhiteSpace(TitleBox.Text) ? L.T("Pengingat") : TitleBox.Text.Trim();
        ReminderAt = at;
        ReminderRepeat = repeat;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
