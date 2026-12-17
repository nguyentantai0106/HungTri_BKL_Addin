using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HungTri.BklAddin.UI
{
    public static class WpfThemeManager
    {
        public static bool IsDark { get; private set; }

        public static bool LoadSavedDarkPref()
        {
            try
            {
                string path = GetPrefPath();
                if (File.Exists(path))
                {
                    string txt = File.ReadAllText(path).Trim();
                    if (string.Equals(txt, "LIGHT", StringComparison.OrdinalIgnoreCase))
                    {
                        IsDark = false;
                        return false;
                    }
                }
            }
            catch { }
            IsDark = true; // Default: Modern Linear Dark Aesthetic (#18181B / #222226 / #2A2A30)
            return true;
        }

        public static void SaveDarkPref(bool dark)
        {
            IsDark = dark;
            try
            {
                string path = GetPrefPath();
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, dark ? "DARK" : "LIGHT");
            }
            catch { }
        }

        private static string GetPrefPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(System.IO.Path.Combine(appData, "HungTri_BKL"), "theme_wpf.cfg");
        }

        public static ResourceDictionary BuildThemeResources(bool dark)
        {
            // Pure Pitch Black OLED Dark (RGB 0,0,0 base matching AutoCAD ModelSpace) + Clean Light
            string baseBg       = dark ? "#000000" : "#F4F5F7";
            string surfaceBg    = dark ? "#08080A" : "#FFFFFF";
            string controlBg    = dark ? "#121216" : "#F1F3F7";
            string controlHover = dark ? "#1C1C24" : "#E5E9F2";
            string borderCol    = dark ? "#1E1E24" : "#E2E5EC";
            string borderStrong = dark ? "#30303B" : "#CBD2E0";
            string accent       = dark ? "#3B82F6" : "#2563EB";
            string accentHover  = dark ? "#2563EB" : "#1D4ED8";
            string accentSubtle = dark ? "#0F1F38" : "#EFF6FF";
            string textPrimary  = dark ? "#FAFAFA" : "#18181B";
            string textBody     = dark ? "#E4E4E7" : "#27272A";
            string textMuted    = dark ? "#9A9AA6" : "#71717A";
            string textDisabled = dark ? "#4B4B55" : "#A1A1AA";
            string rowBg        = dark ? "#000000" : "#FFFFFF";
            string rowAlt       = dark ? "#09090C" : "#F9FAFB";
            string rowHover     = dark ? "#14161E" : "#F1F5F9";
            string rowSelect    = dark ? "#162C4E" : "#DBEAFE";
            string rowSelectFg  = dark ? "#FFFFFF" : "#1E3A8A";
            string gridHeaderBg = dark ? "#050507" : "#F4F5F8";
            string doneBg       = dark ? "#0A1F19" : "#ECFDF5";
            string doneHover    = dark ? "#102E25" : "#D1FAE5";
            string doneFg       = dark ? "#34D399" : "#047857";
            string doneBorder   = dark ? "#164436" : "#A7F3D0";
            string warnRedBg    = dark ? "#2B0E12" : "#FEF2F2";
            string warnRedFg    = dark ? "#FCA5A5" : "#B91C1C";
            string warnAmbBg    = dark ? "#291D09" : "#FFFBEB";
            string warnAmbFg    = dark ? "#FCD34D" : "#B45309";
            string okEditBg     = dark ? "#0A241B" : "#ECFDF5";
            string okEditFg     = dark ? "#6EE7B7" : "#047857";
            string scrollThumb  = dark ? "#2A2A34" : "#CBD5E1";
            string scrollHover  = dark ? "#424250" : "#94A3B8";

            string xaml =
@"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <SolidColorBrush x:Key=""BrushBase"" Color=""" + baseBg + @"""/>
    <SolidColorBrush x:Key=""BrushSurface"" Color=""" + surfaceBg + @"""/>
    <SolidColorBrush x:Key=""BrushControl"" Color=""" + controlBg + @"""/>
    <SolidColorBrush x:Key=""BrushControlHover"" Color=""" + controlHover + @"""/>
    <SolidColorBrush x:Key=""BrushBorder"" Color=""" + borderCol + @"""/>
    <SolidColorBrush x:Key=""BrushBorderStrong"" Color=""" + borderStrong + @"""/>
    <SolidColorBrush x:Key=""BrushAccent"" Color=""" + accent + @"""/>
    <SolidColorBrush x:Key=""BrushAccentHover"" Color=""" + accentHover + @"""/>
    <SolidColorBrush x:Key=""BrushAccentSubtle"" Color=""" + accentSubtle + @"""/>
    <SolidColorBrush x:Key=""BrushTextPrimary"" Color=""" + textPrimary + @"""/>
    <SolidColorBrush x:Key=""BrushTextBody"" Color=""" + textBody + @"""/>
    <SolidColorBrush x:Key=""BrushTextMuted"" Color=""" + textMuted + @"""/>
    <SolidColorBrush x:Key=""BrushTextDisabled"" Color=""" + textDisabled + @"""/>
    <SolidColorBrush x:Key=""BrushRowBg"" Color=""" + rowBg + @"""/>
    <SolidColorBrush x:Key=""BrushRowAlt"" Color=""" + rowAlt + @"""/>
    <SolidColorBrush x:Key=""BrushRowHover"" Color=""" + rowHover + @"""/>
    <SolidColorBrush x:Key=""BrushRowSelect"" Color=""" + rowSelect + @"""/>
    <SolidColorBrush x:Key=""BrushRowSelectFg"" Color=""" + rowSelectFg + @"""/>
    <SolidColorBrush x:Key=""BrushGridHeaderBg"" Color=""" + gridHeaderBg + @"""/>
    <SolidColorBrush x:Key=""BrushDoneBg"" Color=""" + doneBg + @"""/>
    <SolidColorBrush x:Key=""BrushDoneHover"" Color=""" + doneHover + @"""/>
    <SolidColorBrush x:Key=""BrushDoneFg"" Color=""" + doneFg + @"""/>
    <SolidColorBrush x:Key=""BrushDoneBorder"" Color=""" + doneBorder + @"""/>
    <SolidColorBrush x:Key=""BrushWarnRedBg"" Color=""" + warnRedBg + @"""/>
    <SolidColorBrush x:Key=""BrushWarnRedFg"" Color=""" + warnRedFg + @"""/>
    <SolidColorBrush x:Key=""BrushWarnAmbBg"" Color=""" + warnAmbBg + @"""/>
    <SolidColorBrush x:Key=""BrushWarnAmbFg"" Color=""" + warnAmbFg + @"""/>
    <SolidColorBrush x:Key=""BrushOkEditBg"" Color=""" + okEditBg + @"""/>
    <SolidColorBrush x:Key=""BrushOkEditFg"" Color=""" + okEditFg + @"""/>
    <SolidColorBrush x:Key=""BrushScrollThumb"" Color=""" + scrollThumb + @"""/>
    <SolidColorBrush x:Key=""BrushScrollHover"" Color=""" + scrollHover + @"""/>

    <!-- Primary Single-Accent CTA Button with 120ms hover & 0.97 press ScaleTransform -->
    <Style x:Key=""BtnPrimary"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushAccent}""/>
        <Setter Property=""Foreground"" Value=""#FFFFFF""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushAccent}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""14,0""/>
        <Setter Property=""Height"" Value=""32""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""RenderTransformOrigin"" Value=""0.5,0.5""/>
        <Setter Property=""RenderTransform"">
            <Setter.Value><ScaleTransform ScaleX=""1"" ScaleY=""1""/></Setter.Value>
        </Setter>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}""
                            Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushAccentHover}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BrushAccentHover}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard Timeline.DesiredFrameRate=""60"">
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleX)"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleY)"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard Timeline.DesiredFrameRate=""60"">
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleX)"" To=""1"" Duration=""0:0:0.12""/>
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleY)"" To=""1"" Duration=""0:0:0.12""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushControl}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BrushBorder}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextDisabled}""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Neutral Secondary / Ghost Button -->
    <Style x:Key=""BtnSecondary"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushControl}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushBorder}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""12,0""/>
        <Setter Property=""Height"" Value=""32""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""FontWeight"" Value=""Medium""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""RenderTransformOrigin"" Value=""0.5,0.5""/>
        <Setter Property=""RenderTransform"">
            <Setter.Value><ScaleTransform ScaleX=""1"" ScaleY=""1""/></Setter.Value>
        </Setter>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}""
                            Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushControlHover}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BrushBorderStrong}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard Timeline.DesiredFrameRate=""60"">
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleX)"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleY)"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard Timeline.DesiredFrameRate=""60"">
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleX)"" To=""1"" Duration=""0:0:0.12""/>
                                        <DoubleAnimation Storyboard.TargetProperty=""(UIElement.RenderTransform).(ScaleTransform.ScaleY)"" To=""1"" Duration=""0:0:0.12""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Completed Step Subtle Chip Button -->
    <Style x:Key=""BtnDone"" TargetType=""Button"" BasedOn=""{StaticResource BtnSecondary}"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushDoneBg}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushDoneFg}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushDoneBorder}""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
    </Style>

    <!-- Pure Ghost Transparent Icon Button -->
    <Style x:Key=""BtnGhostIcon"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextMuted}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Width"" Value=""34""/>
        <Setter Property=""Height"" Value=""34""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""{TemplateBinding Background}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushControlHover}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextPrimary}""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.35""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Close Window Ghost Button -->
    <Style x:Key=""BtnWinClose"" TargetType=""Button"" BasedOn=""{StaticResource BtnGhostIcon}"">
        <Setter Property=""Width"" Value=""32""/>
        <Setter Property=""Height"" Value=""28""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""Transparent"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#DC2626""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Segmented View Tab Button -->
    <Style x:Key=""BtnSegTab"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextMuted}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""12,0""/>
        <Setter Property=""Height"" Value=""26""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""5"" Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""Tag"" Value=""ACTIVE"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushAccent}""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsMouseOver"" Value=""True""/>
                                <Condition Property=""Tag"" Value=""INACTIVE""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushControlHover}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextPrimary}""/>
                        </MultiTrigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Sleek TextBox -->
    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushControl}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource BrushTextPrimary}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushBorder}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BrushAccent}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Sleek ComboBox -->
    <Style TargetType=""ComboBox"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushControl}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushBorder}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Height"" Value=""30""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Padding"" Value=""8,0,26,0""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBox"">
                    <Grid>
                        <ToggleButton x:Name=""ToggleButton"" Focusable=""False"" ClickMode=""Press""
                                      IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""ToggleButton"">
                                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""{DynamicResource BrushControl}""
                                            BorderBrush=""{DynamicResource BrushBorder}"" BorderThickness=""1"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""24""/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column=""1"" Data=""M 0 0 L 4 4 L 8 0"" Stroke=""{DynamicResource BrushTextMuted}""
                                                  StrokeThickness=""1.5"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BrushBorderStrong}""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name=""ContentSite"" IsHitTestVisible=""False""
                                          Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""10,0,26,0"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <TextBox x:Name=""PART_EditableTextBox"" Visibility=""Hidden"" Background=""Transparent""
                                 BorderThickness=""0"" Margin=""6,0,26,0"" Padding=""2,0""
                                 Foreground=""{DynamicResource BrushTextBody}"" CaretBrush=""{DynamicResource BrushTextPrimary}""
                                 VerticalContentAlignment=""Center""/>
                        <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                            <Border MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""240"" Margin=""0,3,0,0""
                                    CornerRadius=""6"" Background=""{DynamicResource BrushSurface}""
                                    BorderBrush=""{DynamicResource BrushBorderStrong}"" BorderThickness=""1"" Padding=""3"">
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                                    <StackPanel IsItemsHost=""True""/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsEditable"" Value=""True"">
                            <Setter TargetName=""PART_EditableTextBox"" Property=""Visibility"" Value=""Visible""/>
                            <Setter TargetName=""ContentSite"" Property=""Visibility"" Value=""Hidden""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""Padding"" Value=""8,6""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBoxItem"">
                    <Border x:Name=""bd"" CornerRadius=""4"" Background=""Transparent"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushControlHover}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BrushAccentSubtle}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource BrushAccent}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Sleek CheckBox -->
    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""16"" Height=""16"" CornerRadius=""4""
                                Background=""{DynamicResource BrushControl}"" BorderBrush=""{DynamicResource BrushBorderStrong}""
                                BorderThickness=""1"" Margin=""0,0,7,0"" VerticalAlignment=""Center"">
                            <Path x:Name=""chk"" Data=""M 3 8 L 6.5 11.5 L 13 4.5"" Stroke=""#FFFFFF"" StrokeThickness=""1.8""
                                  StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Visibility=""Collapsed""/>
                        </Border>
                        <ContentPresenter VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""{DynamicResource BrushAccent}""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource BrushAccent}""/>
                            <Setter TargetName=""chk"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Clean Virtualized DataGrid (Linear Style, Zero Clipped Headers) -->
    <Style TargetType=""DataGrid"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushSurface}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextBody}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""RowBackground"" Value=""{DynamicResource BrushRowBg}""/>
        <Setter Property=""AlternatingRowBackground"" Value=""{DynamicResource BrushRowAlt}""/>
        <Setter Property=""GridLinesVisibility"" Value=""Horizontal""/>
        <Setter Property=""HorizontalGridLinesBrush"" Value=""{DynamicResource BrushBorder}""/>
        <Setter Property=""HeadersVisibility"" Value=""Column""/>
        <Setter Property=""AutoGenerateColumns"" Value=""False""/>
        <Setter Property=""CanUserAddRows"" Value=""False""/>
        <Setter Property=""CanUserDeleteRows"" Value=""False""/>
        <Setter Property=""CanUserResizeRows"" Value=""False""/>
        <Setter Property=""RowHeight"" Value=""30""/>
        <Setter Property=""ColumnHeaderHeight"" Value=""34""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""SelectionUnit"" Value=""FullRow""/>
        <Setter Property=""EnableRowVirtualization"" Value=""True""/>
        <Setter Property=""EnableColumnVirtualization"" Value=""True""/>
        <Setter Property=""VirtualizingPanel.IsVirtualizing"" Value=""True""/>
        <Setter Property=""VirtualizingPanel.VirtualizationMode"" Value=""Recycling""/>
        <Setter Property=""ScrollViewer.CanContentScroll"" Value=""True""/>
    </Style>

    <Style TargetType=""DataGridColumnHeader"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushGridHeaderBg}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextMuted}""/>
        <Setter Property=""FontSize"" Value=""11""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Padding"" Value=""10,0,8,0""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushBorder}""/>
        <Setter Property=""BorderThickness"" Value=""0,0,0,1""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Left""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    </Style>

    <Style TargetType=""DataGridRow"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Style.Triggers>
            <DataTrigger Binding=""{Binding QaState}"" Value=""MISSING"">
                <Setter Property=""Background"" Value=""{DynamicResource BrushWarnRedBg}""/>
                <Setter Property=""Foreground"" Value=""{DynamicResource BrushWarnRedFg}""/>
            </DataTrigger>
            <DataTrigger Binding=""{Binding QaState}"" Value=""MISMATCH"">
                <Setter Property=""Background"" Value=""{DynamicResource BrushWarnAmbBg}""/>
                <Setter Property=""Foreground"" Value=""{DynamicResource BrushWarnAmbFg}""/>
            </DataTrigger>
            <DataTrigger Binding=""{Binding QaState}"" Value=""EDITED"">
                <Setter Property=""Background"" Value=""{DynamicResource BrushOkEditBg}""/>
                <Setter Property=""Foreground"" Value=""{DynamicResource BrushOkEditFg}""/>
            </DataTrigger>
            <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter Property=""Background"" Value=""{DynamicResource BrushRowHover}""/>
            </Trigger>
            <Trigger Property=""IsSelected"" Value=""True"">
                <Setter Property=""Background"" Value=""{DynamicResource BrushRowSelect}""/>
                <Setter Property=""Foreground"" Value=""{DynamicResource BrushRowSelectFg}""/>
            </Trigger>
        </Style.Triggers>
    </Style>

    <Style TargetType=""DataGridCell"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""10,0,8,0""/>
        <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""DataGridCell"">
                    <Border Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""IsSelected"" Value=""True"">
                <Setter Property=""Background"" Value=""Transparent""/>
                <Setter Property=""Foreground"" Value=""{DynamicResource BrushRowSelectFg}""/>
            </Trigger>
        </Style.Triggers>
    </Style>

    <!-- Thin Modern ScrollBar -->
    <Style TargetType=""ScrollBar"">
        <Setter Property=""Width"" Value=""8""/>
        <Setter Property=""MinWidth"" Value=""8""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Grid Background=""Transparent"">
                        <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""Thumb"">
                                            <Border x:Name=""th"" CornerRadius=""4"" Margin=""1"" Background=""{DynamicResource BrushScrollThumb}""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""th"" Property=""Background"" Value=""{DynamicResource BrushScrollHover}""/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""Orientation"" Value=""Horizontal"">
                <Setter Property=""Width"" Value=""Auto""/>
                <Setter Property=""Height"" Value=""8""/>
                <Setter Property=""MinHeight"" Value=""8""/>
            </Trigger>
        </Style.Triggers>
    </Style>

    <!-- Crisp Tooltip -->
    <Style TargetType=""ToolTip"">
        <Setter Property=""Background"" Value=""{DynamicResource BrushSurface}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource BrushTextPrimary}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BrushBorderStrong}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,6""/>
        <Setter Property=""FontSize"" Value=""12""/>
    </Style>
</ResourceDictionary>";

            return (ResourceDictionary)XamlReader.Parse(xaml);
        }
    }

    /// <summary>
    /// Crisp 1.5px outline Lucide-style SVG vector paths (24x24 viewbox).
    /// </summary>
    public static class SvgIcons
    {
        public const string Wind       = "M 9.59 4.59 A 2 2 0 1 1 11 8 H 2 M 12.59 19.41 A 2 2 0 1 0 14 16 H 2 M 17.73 7.73 A 2.5 2.5 0 1 1 19.5 12 H 2";
        public const string Snowflake  = "M 12 2 V 22 M 2 12 H 22 M 4.93 4.93 L 19.07 19.07 M 19.07 4.93 L 4.93 19.07 M 9 4 L 12 7 L 15 4 M 9 20 L 12 17 L 15 20";
        public const string Chiller    = "M 14 14.76 V 3.5 A 2.5 2.5 0 0 0 9 3.5 V 14.76 A 4.5 4.5 0 1 0 14 14.76 Z";
        public const string Flame      = "M 8.5 14.5 A 2.5 2.5 0 0 0 11 12 C 11 10.62 10.5 9.5 10 8.5 C 12.5 9.5 15 11.5 15 14.5 A 5 5 0 0 1 5 14.5 C 5 11.5 7 9 9 6 C 9 8 10 9 11 9 C 11.5 6.5 12.5 4.5 14.5 3 C 15.5 6 19 8.5 19 13 A 7 7 0 0 1 5 13";
        public const string Bolt       = "M 13 2 L 3 14 H 12 L 11 22 L 21 10 H 12 L 13 2 Z";
        public const string Plug       = "M 12 22 V 17 M 9 8 V 2 M 15 8 V 2 M 18 8 V 13 A 4 4 0 0 1 14 17 H 10 A 4 4 0 0 1 6 13 V 8 Z";
        public const string Droplet    = "M 12 2.69 L 17.66 8.35 A 8 8 0 1 1 6.34 8.35 Z";
        public const string Sliders    = "M 4 21 V 14 M 4 10 V 3 M 12 21 V 12 M 12 8 V 3 M 20 21 V 16 M 20 12 V 3 M 1 14 H 7 M 9 8 H 15 M 17 16 H 23";
        public const string Layers     = "M 12 2 L 2 7 L 12 12 L 22 7 Z M 2 17 L 12 22 L 22 17 M 2 12 L 12 17 L 22 12";
        public const string Sun        = "M 12 7 A 5 5 0 1 0 12 17 A 5 5 0 1 0 12 7 M 12 1 V 3 M 12 21 V 23 M 4.22 4.22 L 5.64 5.64 M 18.36 18.36 L 19.78 19.78 M 1 12 H 3 M 21 12 H 23 M 4.22 19.78 L 5.64 18.36 M 18.36 5.64 L 19.78 4.22";
        public const string Moon       = "M 21 12.79 A 9 9 0 1 1 11.21 3 A 7 7 0 0 0 21 12.79 Z";
        public const string Refresh    = "M 23 4 V 10 H 17 M 1 20 V 14 H 7 M 3.51 9 A 9 9 0 0 1 18.36 5.64 L 23 10 M 1 14 L 5.64 18.36 A 9 9 0 0 0 20.49 15";
        public const string ClearQa    = "M 3 6 H 21 M 8 6 V 4 H 16 V 6 M 19 6 L 18 20 H 6 L 5 6 M 10 11 V 17 M 14 11 V 17";
        public const string WinMin     = "M 5 12 H 19";
        public const string WinMax     = "M 5 5 H 19 V 19 H 5 Z";
        public const string WinClose   = "M 6 6 L 18 18 M 18 6 L 6 18";
        public const string Settings   = "M 12 9 A 3 3 0 1 0 12 15 A 3 3 0 1 0 12 9 M 19.4 15 A 1.65 1.65 0 0 0 19.73 16.82 L 19.79 16.88 A 2 2 0 1 1 16.96 19.71 L 16.9 19.65 A 1.65 1.65 0 0 0 15.08 19.32 A 1.65 1.65 0 0 0 14 20.83 V 21 A 2 2 0 1 1 10 21 V 20.91 A 1.65 1.65 0 0 0 8.92 19.4 A 1.65 1.65 0 0 0 7.1 19.73 L 7.04 19.79 A 2 2 0 1 1 4.21 16.96 L 4.27 16.9 A 1.65 1.65 0 0 0 4.6 15.08 A 1.65 1.65 0 0 0 3.09 14 H 3 A 2 2 0 1 1 3 10 H 3.09 A 1.65 1.65 0 0 0 4.6 8.92 A 1.65 1.65 0 0 0 4.27 7.1 L 4.21 7.04 A 2 2 0 1 1 7.04 4.21 L 7.1 4.27 A 1.65 1.65 0 0 0 8.92 4.6 H 9 A 1.65 1.65 0 0 0 10 3.09 V 3 A 2 2 0 1 1 14 3 V 3.09 A 1.65 1.65 0 0 0 15 4.6 A 1.65 1.65 0 0 0 16.82 4.27 L 16.88 4.21 A 2 2 0 1 1 19.71 7.04 L 19.65 7.1 A 1.65 1.65 0 0 0 19.32 8.92 V 9 A 1.65 1.65 0 0 0 20.83 10 H 21 A 2 2 0 1 1 21 14 H 20.91 A 1.65 1.65 0 0 0 19.4 15 Z";

        public static Viewbox CreateIcon(string pathData, double size, Brush strokeBrush, double strokeThickness)
        {
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = Geometry.Parse(pathData);
            p.Stroke = strokeBrush;
            p.StrokeThickness = strokeThickness;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.Fill = Brushes.Transparent;
            p.Width = 24;
            p.Height = 24;

            Viewbox vb = new Viewbox();
            vb.Width = size;
            vb.Height = size;
            vb.Stretch = Stretch.Uniform;
            vb.Child = p;
            return vb;
        }
    }

    /// <summary>
    /// 60fps CubicEase animations, DWM Windows 11 rounded corners, and GPU-safe Ghost Mode for CAD picking.
    /// </summary>
    public static class WpfNativeEffects
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const uint LWA_ALPHA = 0x00000002;

        public static void ApplyDwmRoundedCorners(Window win, bool rounded)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                int pref = rounded ? 2 : 1; // DWMWCP_ROUND = 2, DWMWCP_DONOTROUND = 1
                DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
            }
            catch { }
        }

        private static DispatcherTimer _ghostRestoreTimer;

        /// <summary>
        /// GPU-safe smooth Ghost Mode for AutoCAD picking while preserving AllowsTransparency="False":
        /// Smoothly fades window to 25% translucent click-through ghost without closing/reopening,
        /// then smoothly fades back to 100% and restores pure GPU DirectX rendering immediately on return.
        /// </summary>
        public static void SetGhostMode(Window win, bool enableGhost)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;

                if (_ghostRestoreTimer != null)
                {
                    _ghostRestoreTimer.Stop();
                    _ghostRestoreTimer = null;
                }

                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                if (enableGhost)
                {
                    win.IsHitTestVisible = false;
                    SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_LAYERED | WS_EX_TRANSPARENT);
                    SetLayeredWindowAttributes(hwnd, 0, 64, LWA_ALPHA);
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                }
                else
                {
                    win.IsHitTestVisible = true;
                    // Non-blocking 60fps CubicEase fade back up 64 -> 255 (~160ms), then strip WS_EX_LAYERED
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    _ghostRestoreTimer = new DispatcherTimer(DispatcherPriority.Render);
                    _ghostRestoreTimer.Interval = TimeSpan.FromMilliseconds(16);
                    _ghostRestoreTimer.Tick += delegate
                    {
                        double t = Math.Min(1.0, sw.Elapsed.TotalMilliseconds / 160.0);
                        double inv = 1.0 - t;
                        double ease = 1.0 - (inv * inv * inv);
                        byte alpha = (byte)(64 + (int)((255 - 64) * ease));
                        SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
                        if (t >= 1.0)
                        {
                            if (_ghostRestoreTimer != null) { _ghostRestoreTimer.Stop(); _ghostRestoreTimer = null; }
                            int curEx = GetWindowLong(hwnd, GWL_EXSTYLE);
                            SetWindowLong(hwnd, GWL_EXSTYLE, curEx & ~(WS_EX_LAYERED | WS_EX_TRANSPARENT));
                        }
                    };
                    _ghostRestoreTimer.Start();
                }
            }
            catch { }
        }

        /// <summary>
        /// Staggered 60fps CubicEase entrance animation: Opacity 0->1 + TranslateY 16->0 with 45ms stagger.
        /// </summary>
        public static void AnimateStaggeredEntrance(params FrameworkElement[] elements)
        {
            if (elements == null) return;
            int delayMs = 0;
            for (int i = 0; i < elements.Length; i++)
            {
                FrameworkElement el = elements[i];
                if (el == null || el.Visibility != Visibility.Visible) continue;

                TranslateTransform tt = el.RenderTransform as TranslateTransform;
                if (tt == null)
                {
                    tt = new TranslateTransform(0, 0);
                    el.RenderTransform = tt;
                }

                el.CacheMode = new BitmapCache();
                el.Opacity = 0.0;
                tt.Y = 14.0;

                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(240);
                TimeSpan begin = TimeSpan.FromMilliseconds(delayMs);

                DoubleAnimation opAnim = new DoubleAnimation(0.0, 1.0, dur);
                opAnim.BeginTime = begin;
                opAnim.EasingFunction = ease;
                Timeline.SetDesiredFrameRate(opAnim, 60);

                DoubleAnimation yAnim = new DoubleAnimation(14.0, 0.0, dur);
                yAnim.BeginTime = begin;
                yAnim.EasingFunction = ease;
                Timeline.SetDesiredFrameRate(yAnim, 60);

                // Clear BitmapCache right after transition ends so DataGrid interactions stay crisp and zero-lag!
                FrameworkElement capturedEl = el;
                yAnim.Completed += delegate
                {
                    capturedEl.CacheMode = null;
                };

                el.BeginAnimation(UIElement.OpacityProperty, opAnim);
                tt.BeginAnimation(TranslateTransform.YProperty, yAnim);

                delayMs += 45;
            }
        }
    }
}
