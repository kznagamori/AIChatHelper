using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AIChatHelper.Views.Controls;

/// <summary>
/// 設定値の文字列リストを追加、削除、並べ替えできる共通エディターです。
/// </summary>
public partial class EditableStringListEditor : UserControl
{
	public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
		nameof(Title),
		typeof(string),
		typeof(EditableStringListEditor),
		new PropertyMetadata(string.Empty));

	public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
		nameof(ItemsSource),
		typeof(IEnumerable),
		typeof(EditableStringListEditor),
		new PropertyMetadata(null));

	public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
		nameof(SelectedItem),
		typeof(object),
		typeof(EditableStringListEditor),
		new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

	public static readonly DependencyProperty AddCommandProperty = RegisterCommand(nameof(AddCommand));
	public static readonly DependencyProperty RemoveCommandProperty = RegisterCommand(nameof(RemoveCommand));
	public static readonly DependencyProperty MoveUpCommandProperty = RegisterCommand(nameof(MoveUpCommand));
	public static readonly DependencyProperty MoveDownCommandProperty = RegisterCommand(nameof(MoveDownCommand));

	public EditableStringListEditor()
	{
		InitializeComponent();
	}

	public string Title
	{
		get => (string)GetValue(TitleProperty);
		set => SetValue(TitleProperty, value);
	}

	public IEnumerable? ItemsSource
	{
		get => (IEnumerable?)GetValue(ItemsSourceProperty);
		set => SetValue(ItemsSourceProperty, value);
	}

	public object? SelectedItem
	{
		get => GetValue(SelectedItemProperty);
		set => SetValue(SelectedItemProperty, value);
	}

	public ICommand? AddCommand
	{
		get => (ICommand?)GetValue(AddCommandProperty);
		set => SetValue(AddCommandProperty, value);
	}

	public ICommand? RemoveCommand
	{
		get => (ICommand?)GetValue(RemoveCommandProperty);
		set => SetValue(RemoveCommandProperty, value);
	}

	public ICommand? MoveUpCommand
	{
		get => (ICommand?)GetValue(MoveUpCommandProperty);
		set => SetValue(MoveUpCommandProperty, value);
	}

	public ICommand? MoveDownCommand
	{
		get => (ICommand?)GetValue(MoveDownCommandProperty);
		set => SetValue(MoveDownCommandProperty, value);
	}

	private static DependencyProperty RegisterCommand(string name)
	{
		return DependencyProperty.Register(
			name,
			typeof(ICommand),
			typeof(EditableStringListEditor),
			new PropertyMetadata(null));
	}
}
