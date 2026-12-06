using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Win11DeployStudio.UI
{
    public static class ThemeManager
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyWindowTitleBarTheme(Window window, bool isDark)
        {
            try
            {
                var helper = new WindowInteropHelper(window);
                if (helper.Handle != IntPtr.Zero)
                {
                    int useDark = isDark ? 1 : 0;
                    // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 11 / Win10 2004+)
                    DwmSetWindowAttribute(helper.Handle, 20, ref useDark, Marshal.SizeOf(typeof(int)));
                }
            }
            catch { }
        }

        public static void ApplyTheme(ResourceDictionary resources, bool isDark)
        {
            if (isDark)
            {
                SetBrush(resources, "BgBrush", "#0B0F17");
                SetBrush(resources, "CardBrush", "#131A26");
                SetBrush(resources, "SurfaceBrush", "#1A2334");
                SetBrush(resources, "InputBrush", "#0E141F");
                SetBrush(resources, "HoverBrush", "#222E44");
                SetBrush(resources, "BorderBrushTheme", "#263248");
                SetBrush(resources, "FgBrush", "#F1F5F9");
                SetBrush(resources, "MutedBrush", "#94A3B8");
                SetBrush(resources, "AccentBrush", "#3B82F6");
                SetBrush(resources, "AccentHoverBrush", "#60A5FA");
                SetBrush(resources, "AccentSoftBrush", "#1D3557");
                SetBrush(resources, "AccentFgBrush", "#FFFFFF");
                SetBrush(resources, "LogBgBrush", "#090D14");
                SetBrush(resources, "LogFgBrush", "#A7F3D0");
                SetBrush(resources, "SuccessBrush", "#10B981");
                SetBrush(resources, "WarnBrush", "#F59E0B");
                SetBrush(resources, "DangerBrush", "#EF4444");
            }
            else
            {
                SetBrush(resources, "BgBrush", "#EEF2F7");
                SetBrush(resources, "CardBrush", "#FFFFFF");
                SetBrush(resources, "SurfaceBrush", "#F8FAFC");
                SetBrush(resources, "InputBrush", "#FFFFFF");
                SetBrush(resources, "HoverBrush", "#E2E8F0");
                SetBrush(resources, "BorderBrushTheme", "#CBD5E1");
                SetBrush(resources, "FgBrush", "#0F172A");
                SetBrush(resources, "MutedBrush", "#475569");
                SetBrush(resources, "AccentBrush", "#2563EB");
                SetBrush(resources, "AccentHoverBrush", "#1D4ED8");
                SetBrush(resources, "AccentSoftBrush", "#DBEAFE");
                SetBrush(resources, "AccentFgBrush", "#FFFFFF");
                SetBrush(resources, "LogBgBrush", "#0F172A");
                SetBrush(resources, "LogFgBrush", "#E2E8F0");
                SetBrush(resources, "SuccessBrush", "#059669");
                SetBrush(resources, "WarnBrush", "#D97706");
                SetBrush(resources, "DangerBrush", "#DC2626");
            }
        }

        public static void InstallModernStyles(ResourceDictionary resources)
        {
            string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

  <!-- Default TextBlock Foreground -->
  <Style TargetType=""{x:Type TextBlock}"">
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
  </Style>

  <!-- Bouncy Secondary Button Style -->
  <Style TargetType=""{x:Type Button}"">
    <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushTheme}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Padding"" Value=""13,6""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""RenderTransformOrigin"" Value=""0.5,0.5""/>
    <Setter Property=""RenderTransform"">
      <Setter.Value><ScaleTransform ScaleX=""1"" ScaleY=""1""/></Setter.Value>
    </Setter>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type Button}"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Opacity"" Value=""0.45""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <EventTrigger RoutedEvent=""MouseEnter"">
        <BeginStoryboard>
          <Storyboard>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleX)"" To=""1.03"" Duration=""0:0:0.18"">
              <DoubleAnimation.EasingFunction><BackEase EasingMode=""EaseOut"" Amplitude=""0.45""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleY)"" To=""1.03"" Duration=""0:0:0.18"">
              <DoubleAnimation.EasingFunction><BackEase EasingMode=""EaseOut"" Amplitude=""0.45""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
          </Storyboard>
        </BeginStoryboard>
      </EventTrigger>
      <EventTrigger RoutedEvent=""MouseLeave"">
        <BeginStoryboard>
          <Storyboard>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleX)"" To=""1.0"" Duration=""0:0:0.16"">
              <DoubleAnimation.EasingFunction><CubicEase EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleY)"" To=""1.0"" Duration=""0:0:0.16"">
              <DoubleAnimation.EasingFunction><CubicEase EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
          </Storyboard>
        </BeginStoryboard>
      </EventTrigger>
      <EventTrigger RoutedEvent=""PreviewMouseLeftButtonDown"">
        <BeginStoryboard>
          <Storyboard>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleX)"" To=""0.96"" Duration=""0:0:0.08""/>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleY)"" To=""0.96"" Duration=""0:0:0.08""/>
          </Storyboard>
        </BeginStoryboard>
      </EventTrigger>
      <EventTrigger RoutedEvent=""PreviewMouseLeftButtonUp"">
        <BeginStoryboard>
          <Storyboard>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleX)"" To=""1.03"" Duration=""0:0:0.22"">
              <DoubleAnimation.EasingFunction><BackEase EasingMode=""EaseOut"" Amplitude=""0.55""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
            <DoubleAnimation Storyboard.TargetProperty=""RenderTransform.(ScaleTransform.ScaleY)"" To=""1.03"" Duration=""0:0:0.22"">
              <DoubleAnimation.EasingFunction><BackEase EasingMode=""EaseOut"" Amplitude=""0.55""/></DoubleAnimation.EasingFunction>
            </DoubleAnimation>
          </Storyboard>
        </BeginStoryboard>
      </EventTrigger>
    </Style.Triggers>
  </Style>

  <!-- Primary Accent Button Style -->
  <Style x:Key=""PrimaryButtonStyle"" TargetType=""{x:Type Button}"" BasedOn=""{StaticResource {x:Type Button}}"">
    <Setter Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource AccentFgBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Height"" Value=""36""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type Button}"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""1"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentHoverBrush}""/>
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentHoverBrush}""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Opacity"" Value=""0.45""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern TextBox Style -->
  <Style TargetType=""{x:Type TextBox}"">
    <Setter Property=""Background"" Value=""{DynamicResource InputBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushTheme}""/>
    <Setter Property=""CaretBrush"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Padding"" Value=""8,4""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type TextBox}"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""7"">
            <ScrollViewer x:Name=""PART_ContentHost"" Margin=""2,0""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsKeyboardFocused"" Value=""True"">
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
              <Setter TargetName=""bd"" Property=""BorderThickness"" Value=""1.5""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern CheckBox Style (Dead-center in DataGrid, crisp vector tick, full-row hit target) -->
  <Style TargetType=""{x:Type CheckBox}"">
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type CheckBox}"">
          <Grid Background=""Transparent"" SnapsToDevicePixels=""True"">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width=""Auto""/>
              <ColumnDefinition Width=""*""/>
            </Grid.ColumnDefinitions>
            <Border x:Name=""box"" Width=""18"" Height=""18"" CornerRadius=""5""
                    Background=""{DynamicResource InputBrush}""
                    BorderBrush=""{DynamicResource BorderBrushTheme}"" BorderThickness=""1.5""
                    VerticalAlignment=""Center"" HorizontalAlignment=""Center"">
              <Path x:Name=""chk"" Width=""10"" Height=""8"" Stretch=""Uniform""
                    Data=""M 1,4.5 L 3.8,7.5 L 9,1.2"" Stroke=""#FFFFFF""
                    StrokeThickness=""2.0"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""
                    StrokeLineJoin=""Round"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""
                    Visibility=""Collapsed""/>
            </Border>
            <ContentPresenter x:Name=""cp"" Grid.Column=""1"" Margin=""8,0,0,0""
                              VerticalAlignment=""Center"" HorizontalAlignment=""Left""
                              RecognizesAccessKey=""True""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""HasContent"" Value=""False"">
              <Setter TargetName=""cp"" Property=""Visibility"" Value=""Collapsed""/>
            </Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""box"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
              <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
              <Setter TargetName=""chk"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentHoverBrush}""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Opacity"" Value=""0.45""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern RadioButton Style -->
  <Style TargetType=""{x:Type RadioButton}"">
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Margin"" Value=""0,4,0,4""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type RadioButton}"">
          <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
            <Border x:Name=""ring"" Width=""18"" Height=""18"" CornerRadius=""9""
                    Background=""{DynamicResource InputBrush}""
                    BorderBrush=""{DynamicResource BorderBrushTheme}"" BorderThickness=""1.5""
                    Margin=""0,0,8,0"" VerticalAlignment=""Center"">
              <Ellipse x:Name=""dot"" Width=""8"" Height=""8"" Fill=""#FFFFFF"" Visibility=""Collapsed""/>
            </Border>
            <ContentPresenter VerticalAlignment=""Center""/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""ring"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
              <Setter TargetName=""ring"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
              <Setter TargetName=""dot"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""ring"" Property=""BorderBrush"" Value=""{DynamicResource AccentHoverBrush}""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern ProgressBar Style -->
  <Style TargetType=""{x:Type ProgressBar}"">
    <Setter Property=""Height"" Value=""10""/>
    <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource AccentBrush}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type ProgressBar}"">
          <Grid>
            <Border x:Name=""PART_Track"" CornerRadius=""5"" Background=""{TemplateBinding Background}""
                    BorderBrush=""{DynamicResource BorderBrushTheme}"" BorderThickness=""1""/>
            <Border x:Name=""PART_Indicator"" CornerRadius=""5"" HorizontalAlignment=""Left""
                    Background=""{TemplateBinding Foreground}""/>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Sleek Pill ScrollBar (Vertical & Horizontal) -->
  <Style TargetType=""{x:Type ScrollBar}"">
    <Setter Property=""Width"" Value=""9""/>
    <Setter Property=""MinWidth"" Value=""9""/>
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type ScrollBar}"">
          <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType=""{x:Type Thumb}"">
                    <Border x:Name=""thumbBd"" Background=""{DynamicResource BorderBrushTheme}"" CornerRadius=""4"" Margin=""1""/>
                    <ControlTemplate.Triggers>
                      <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""thumbBd"" Property=""Background"" Value=""{DynamicResource MutedBrush}""/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property=""Orientation"" Value=""Horizontal"">
        <Setter Property=""Width"" Value=""Auto""/>
        <Setter Property=""MinWidth"" Value=""0""/>
        <Setter Property=""Height"" Value=""9""/>
        <Setter Property=""MinHeight"" Value=""9""/>
        <Setter Property=""Template"">
          <Setter.Value>
            <ControlTemplate TargetType=""{x:Type ScrollBar}"">
              <Track x:Name=""PART_Track"" IsDirectionReversed=""False"">
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template>
                      <ControlTemplate TargetType=""{x:Type Thumb}"">
                        <Border x:Name=""thumbBd"" Background=""{DynamicResource BorderBrushTheme}"" CornerRadius=""4"" Margin=""1""/>
                        <ControlTemplate.Triggers>
                          <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""thumbBd"" Property=""Background"" Value=""{DynamicResource MutedBrush}""/>
                          </Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate>
                    </Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- Modern ComboBox ControlTemplate (Editable & Non-Editable) -->
  <Style TargetType=""{x:Type ComboBox}"">
    <Setter Property=""Background"" Value=""{DynamicResource InputBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushTheme}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Padding"" Value=""10,4""/>
    <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type ComboBox}"">
          <Grid>
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                    BorderBrush=""{TemplateBinding BorderBrush}""
                    BorderThickness=""{TemplateBinding BorderThickness}""
                    CornerRadius=""7"">
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width=""*""/>
                  <ColumnDefinition Width=""30""/>
                </Grid.ColumnDefinitions>
                <ContentPresenter x:Name=""ContentSite"" IsHitTestVisible=""False""
                                  Content=""{TemplateBinding SelectionBoxItem}""
                                  ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                  Margin=""10,3,6,3"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                <TextBox x:Name=""PART_EditableTextBox"" Visibility=""Hidden"" IsReadOnly=""{TemplateBinding IsReadOnly}""
                         Background=""Transparent"" BorderThickness=""0"" Foreground=""{DynamicResource FgBrush}""
                         Margin=""6,0,2,0"" Height=""30"" VerticalContentAlignment=""Center"">
                  <TextBox.Template>
                    <ControlTemplate TargetType=""{x:Type TextBox}"">
                      <ScrollViewer x:Name=""PART_ContentHost"" Margin=""2,0""/>
                    </ControlTemplate>
                  </TextBox.Template>
                </TextBox>
                <ToggleButton Grid.ColumnSpan=""2"" Focusable=""False"" ClickMode=""Press""
                              IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                  <ToggleButton.Template>
                    <ControlTemplate TargetType=""{x:Type ToggleButton}"">
                      <Grid Background=""Transparent"">
                        <Path HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,10,0""
                              Data=""M 0,0 L 4.5,4.5 L 9,0"" Stroke=""{DynamicResource MutedBrush}""
                              StrokeThickness=""1.7"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""/>
                      </Grid>
                    </ControlTemplate>
                  </ToggleButton.Template>
                </ToggleButton>
              </Grid>
            </Border>
            <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                   AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Slide"">
              <Border x:Name=""DropDownBorder"" MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""260""
                      Margin=""0,4,0,0"" Background=""{DynamicResource CardBrush}""
                      BorderBrush=""{DynamicResource BorderBrushTheme}"" BorderThickness=""1"" CornerRadius=""8"">
                <ScrollViewer SnapsToDevicePixels=""True"" Padding=""4"">
                  <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Contained""/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsEditable"" Value=""True"">
              <Setter TargetName=""PART_EditableTextBox"" Property=""Visibility"" Value=""Visible""/>
              <Setter TargetName=""ContentSite"" Property=""Visibility"" Value=""Hidden""/>
            </Trigger>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern ComboBoxItem -->
  <Style TargetType=""{x:Type ComboBoxItem}"">
    <Setter Property=""Background"" Value=""{DynamicResource CardBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""Padding"" Value=""10,6""/>
    <Style.Triggers>
      <Trigger Property=""IsHighlighted"" Value=""True"">
        <Setter Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- Modern DataGrid & Headers -->
  <Style TargetType=""{x:Type DataGridColumnHeader}"">
    <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource MutedBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushTheme}""/>
    <Setter Property=""BorderThickness"" Value=""0,0,0,1""/>
    <Setter Property=""Padding"" Value=""10,7""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""FontSize"" Value=""12""/>
  </Style>
  <Style TargetType=""{x:Type DataGridRow}"">
    <Setter Property=""Background"" Value=""{DynamicResource CardBrush}""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""Height"" Value=""34""/>
    <Style.Triggers>
      <Trigger Property=""IsMouseOver"" Value=""True"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
      </Trigger>
      <Trigger Property=""IsSelected"" Value=""True"">
        <Setter Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- Modern Collapsible Card Expander -->
  <Style TargetType=""{x:Type Expander}"">
    <Setter Property=""Foreground"" Value=""{DynamicResource FgBrush}""/>
    <Setter Property=""Background"" Value=""{DynamicResource CardBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushTheme}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Margin"" Value=""0,0,0,10""/>
    <Setter Property=""IsExpanded"" Value=""True""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""{x:Type Expander}"">
          <Border Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""12"" SnapsToDevicePixels=""True"">
            <StackPanel>
              <ToggleButton x:Name=""HeaderSite"" IsChecked=""{Binding IsExpanded, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}""
                            Content=""{TemplateBinding Header}"" ContentTemplate=""{TemplateBinding HeaderTemplate}""
                            Cursor=""Hand"" Focusable=""False"">
                <ToggleButton.Template>
                  <ControlTemplate TargetType=""{x:Type ToggleButton}"">
                    <Border x:Name=""hdrBd"" Background=""Transparent"" CornerRadius=""11"" Padding=""16,12"">
                      <Grid>
                        <Grid.ColumnDefinitions>
                          <ColumnDefinition Width=""*""/>
                          <ColumnDefinition Width=""Auto""/>
                        </Grid.ColumnDefinitions>
                        <ContentPresenter Grid.Column=""0"" Content=""{TemplateBinding Content}""
                                          ContentTemplate=""{TemplateBinding ContentTemplate}""
                                          VerticalAlignment=""Center""/>
                        <Border Grid.Column=""1"" Width=""26"" Height=""26"" CornerRadius=""6""
                                Background=""{DynamicResource SurfaceBrush}"" VerticalAlignment=""Center"">
                          <Path x:Name=""arrow"" Data=""M 1,2 L 6,7 L 11,2"" Width=""12"" Height=""9""
                                Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.8""
                                StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""
                                HorizontalAlignment=""Center"" VerticalAlignment=""Center""
                                RenderTransformOrigin=""0.5,0.5"">
                            <Path.RenderTransform>
                              <RotateTransform Angle=""0""/>
                            </Path.RenderTransform>
                          </Path>
                        </Border>
                      </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""hdrBd"" Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
                        <Setter TargetName=""arrow"" Property=""Stroke"" Value=""{DynamicResource AccentHoverBrush}""/>
                      </Trigger>
                      <Trigger Property=""IsChecked"" Value=""True"">
                        <Trigger.EnterActions>
                          <BeginStoryboard>
                            <Storyboard>
                              <DoubleAnimation Storyboard.TargetName=""arrow""
                                               Storyboard.TargetProperty=""RenderTransform.(RotateTransform.Angle)""
                                               To=""180"" Duration=""0:0:0.20"">
                                <DoubleAnimation.EasingFunction><CubicEase EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction>
                              </DoubleAnimation>
                            </Storyboard>
                          </BeginStoryboard>
                        </Trigger.EnterActions>
                        <Trigger.ExitActions>
                          <BeginStoryboard>
                            <Storyboard>
                              <DoubleAnimation Storyboard.TargetName=""arrow""
                                               Storyboard.TargetProperty=""RenderTransform.(RotateTransform.Angle)""
                                               To=""0"" Duration=""0:0:0.20"">
                                <DoubleAnimation.EasingFunction><CubicEase EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction>
                              </DoubleAnimation>
                            </Storyboard>
                          </BeginStoryboard>
                        </Trigger.ExitActions>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </ToggleButton.Template>
              </ToggleButton>
              <Border x:Name=""ExpandSite"" Visibility=""Collapsed"" Padding=""16,2,16,14"">
                <ContentPresenter/>
              </Border>
            </StackPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsExpanded"" Value=""True"">
              <Setter TargetName=""ExpandSite"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

            var rd = (ResourceDictionary)XamlReader.Parse(xaml);
            resources.MergedDictionaries.Add(rd);
        }

        private static void SetBrush(ResourceDictionary resources, string key, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            resources[key] = new SolidColorBrush(color);
        }
    }
}
