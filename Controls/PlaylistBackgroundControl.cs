using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DjGopStudio.Controls
{
    public class PlaylistBackgroundControl : Grid, IDisposable
    {
        public static readonly string FileDialogFilter =
            "Toate imaginile suportate|*.png;*.jpg;*.jpeg;*.jpe;*.jfif;*.bmp;*.dib;*.gif;*.tif;*.tiff;*.ico;*.wdp;*.jxr;*.hdp;*.webp;*.heic;*.heif;*.avif" +
            "|Imagini animate (GIF)|*.gif" +
            "|Imagini fixe standard (PNG, JPG, BMP, TIFF, ICO, JXR)|*.png;*.jpg;*.jpeg;*.jpe;*.jfif;*.bmp;*.dib;*.tif;*.tiff;*.ico;*.wdp;*.jxr;*.hdp" +
            "|Imagini moderne (necesită codec Windows: WebP, HEIC, AVIF)|*.webp;*.heic;*.heif;*.avif" +
            "|Toate fișierele|*.*";

        private static BitmapImage _defaultLogo;
        private static BitmapImage GetDefaultLogo()
        {
            if (_defaultLogo == null)
            {
                try
                {
                    var img = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png"));
                    img.Freeze();
                    _defaultLogo = img;
                }
                catch { }
            }
            return _defaultLogo;
        }

        private readonly Image _imageOut;
        private readonly Image _image;
        private readonly DispatcherTimer _timer;
        private List<BitmapSource> _frames;
        private List<int> _delaysMs;
        private int _frameIndex;
        private string _currentPath;
        private bool _isDefault;
        private bool _hasLoadedOnce;
        private long _fadeGeneration;

        public PlaylistBackgroundControl()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;

            _imageOut = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Stretch = Stretch.UniformToFill,
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_imageOut, BitmapScalingMode.HighQuality);
            Children.Add(_imageOut);

            _image = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Stretch = Stretch.UniformToFill,
                Opacity = 1.0,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            Children.Add(_image);

            _timer = new DispatcherTimer(DispatcherPriority.Render);
            _timer.Tick += Timer_Tick;

            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) Resume();
                else Pause();
            };
        }

        protected override Size MeasureOverride(Size constraint)
        {
            double w = double.IsInfinity(constraint.Width) ? 0 : constraint.Width;
            double h = double.IsInfinity(constraint.Height) ? 0 : constraint.Height;
            base.MeasureOverride(new Size(w, h));
            return new Size(0, 0);
        }

        public bool FadeEnabled { get; set; } = true;
        public int FadeDurationMs { get; set; } = 650;

        public Stretch StretchMode
        {
            get => _image.Stretch;
            set
            {
                _image.Stretch = value;
                _imageOut.Stretch = value;
            }
        }

        public double BgOpacity
        {
            get => this.Opacity;
            set => this.Opacity = Math.Clamp(value, 0.0, 1.0);
        }

        public bool IsAnimated => _frames != null && _frames.Count > 1;
        public string CurrentPath => _currentPath;

        private void TransitionTo(ImageSource nextSource, bool allowFade)
        {
            _fadeGeneration++;
            long gen = _fadeGeneration;
            var prevSource = _image.Source;

            _image.BeginAnimation(UIElement.OpacityProperty, null);
            _imageOut.BeginAnimation(UIElement.OpacityProperty, null);

            if (!allowFade || !FadeEnabled || !_hasLoadedOnce || !IsVisible || prevSource == null || ReferenceEquals(prevSource, nextSource))
            {
                _imageOut.Source = null;
                _imageOut.Opacity = 0.0;
                _image.Source = nextSource;
                _image.Opacity = 1.0;
                _hasLoadedOnce = true;
                return;
            }

            _imageOut.Source = prevSource;
            _imageOut.Opacity = 1.0;
            _image.Source = nextSource;
            _image.Opacity = 0.0;
            _hasLoadedOnce = true;

            var dur = new Duration(TimeSpan.FromMilliseconds(Math.Clamp(FadeDurationMs, 150, 2000)));
            var fadeIn = new DoubleAnimation(0.0, 1.0, dur)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            var fadeOut = new DoubleAnimation(1.0, 0.0, dur)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            fadeIn.Completed += (s, e) =>
            {
                if (gen != _fadeGeneration) return;
                _imageOut.BeginAnimation(UIElement.OpacityProperty, null);
                _imageOut.Source = null;
                _imageOut.Opacity = 0.0;
                _image.BeginAnimation(UIElement.OpacityProperty, null);
                _image.Opacity = 1.0;
            };

            _image.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            _imageOut.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        public void LoadImage(string path, bool fallbackToDefaultLogo)
        {
            string normalized = (path ?? "").Trim();
            if (string.IsNullOrEmpty(normalized))
            {
                if (_isDefault && fallbackToDefaultLogo && _image.Source != null) return;
                ClearAnimation();
                _currentPath = "";
                _isDefault = fallbackToDefaultLogo;
                TransitionTo(fallbackToDefaultLogo ? GetDefaultLogo() : null, true);
                return;
            }

            if (string.Equals(_currentPath, normalized, StringComparison.OrdinalIgnoreCase) && !_isDefault && _image.Source != null)
                return;

            ClearAnimation();
            _currentPath = normalized;
            _isDefault = false;

            if (!File.Exists(normalized))
            {
                _currentPath = "";
                _isDefault = fallbackToDefaultLogo;
                TransitionTo(fallbackToDefaultLogo ? GetDefaultLogo() : null, true);
                return;
            }

            try
            {
                string ext = Path.GetExtension(normalized).ToLowerInvariant();
                if (ext == ".gif" && TryLoadAnimatedGif(normalized, out var firstFrame))
                {
                    TransitionTo(firstFrame, true);
                    if (IsVisible) Resume();
                    return;
                }

                var staticBmp = LoadStaticImage(normalized);
                TransitionTo(staticBmp, true);
            }
            catch (Exception ex)
            {
                App.LogCrash("PlaylistBackground.LoadImage", ex);
                ClearAnimation();
                _currentPath = "";
                _isDefault = fallbackToDefaultLogo;
                TransitionTo(fallbackToDefaultLogo ? GetDefaultLogo() : null, true);
            }
        }

        private static BitmapImage LoadStaticImage(string path)
        {
            int pixelW = 0;
            try
            {
                using var peekFs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var dec = BitmapDecoder.Create(peekFs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (dec.Frames.Count > 0) pixelW = dec.Frames[0].PixelWidth;
            }
            catch { }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (pixelW > 1920) bmp.DecodePixelWidth = 1920;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        private bool TryLoadAnimatedGif(string path, out BitmapSource firstFrame)
        {
            firstFrame = null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count <= 1) return false;

            int fullW = decoder.Frames[0].PixelWidth;
            int fullH = decoder.Frames[0].PixelHeight;
            try
            {
                if (decoder.Metadata is BitmapMetadata gMeta)
                {
                    if (gMeta.ContainsQuery("/logscrdesc/Width")) fullW = Math.Max(1, Convert.ToInt32(gMeta.GetQuery("/logscrdesc/Width")));
                    if (gMeta.ContainsQuery("/logscrdesc/Height")) fullH = Math.Max(1, Convert.ToInt32(gMeta.GetQuery("/logscrdesc/Height")));
                }
            }
            catch { }

            double scale = 1.0;
            int maxDim = Math.Max(fullW, fullH);
            if (maxDim > 1280) scale = 1280.0 / maxDim;
            int outW = Math.Max(1, (int)Math.Round(fullW * scale));
            int outH = Math.Max(1, (int)Math.Round(fullH * scale));

            int maxFrames = Math.Min(decoder.Frames.Count, 300);
            var frames = new List<BitmapSource>(maxFrames);
            var delays = new List<int>(maxFrames);

            RenderTargetBitmap canvas = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
            BitmapSource previousSnapshot = null;

            for (int i = 0; i < maxFrames; i++)
            {
                var raw = decoder.Frames[i];
                int left = 0, top = 0, fw = raw.PixelWidth, fh = raw.PixelHeight;
                int delayCs = 10;
                int disposal = 0;

                try
                {
                    if (raw.Metadata is BitmapMetadata fm)
                    {
                        if (fm.ContainsQuery("/imgdesc/Left")) left = Convert.ToInt32(fm.GetQuery("/imgdesc/Left"));
                        if (fm.ContainsQuery("/imgdesc/Top")) top = Convert.ToInt32(fm.GetQuery("/imgdesc/Top"));
                        if (fm.ContainsQuery("/imgdesc/Width")) fw = Convert.ToInt32(fm.GetQuery("/imgdesc/Width"));
                        if (fm.ContainsQuery("/imgdesc/Height")) fh = Convert.ToInt32(fm.GetQuery("/imgdesc/Height"));
                        if (fm.ContainsQuery("/grctlext/Delay")) delayCs = Convert.ToInt32(fm.GetQuery("/grctlext/Delay"));
                        if (fm.ContainsQuery("/grctlext/Disposal")) disposal = Convert.ToInt32(fm.GetQuery("/grctlext/Disposal"));
                    }
                }
                catch { }

                if (disposal == 3)
                {
                    var snap = new WriteableBitmap(canvas);
                    snap.Freeze();
                    previousSnapshot = snap;
                }

                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawImage(raw, new Rect(left * scale, top * scale, fw * scale, fh * scale));
                }
                canvas.Render(dv);

                var composed = new WriteableBitmap(canvas);
                composed.Freeze();
                frames.Add(composed);
                delays.Add(Math.Max(20, (delayCs <= 0 ? 10 : delayCs) * 10));

                if (disposal == 2)
                {
                    var clearCanvas = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
                    var cdv = new DrawingVisual();
                    using (var dc = cdv.RenderOpen())
                    {
                        var fullRect = new Rect(0, 0, outW, outH);
                        var hole = new Rect(left * scale, top * scale, fw * scale, fh * scale);
                        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(fullRect), new RectangleGeometry(hole));
                        dc.PushClip(clip);
                        dc.DrawImage(composed, fullRect);
                        dc.Pop();
                    }
                    clearCanvas.Render(cdv);
                    canvas = clearCanvas;
                }
                else if (disposal == 3 && previousSnapshot != null)
                {
                    canvas.Clear();
                    var rdv = new DrawingVisual();
                    using (var dc = rdv.RenderOpen())
                    {
                        dc.DrawImage(previousSnapshot, new Rect(0, 0, outW, outH));
                    }
                    canvas.Render(rdv);
                }
            }

            _frames = frames;
            _delaysMs = delays;
            _frameIndex = 0;
            firstFrame = _frames[0];
            return true;
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            if (_frames == null || _frames.Count <= 1) { _timer.Stop(); return; }
            _frameIndex = (_frameIndex + 1) % _frames.Count;
            _image.Source = _frames[_frameIndex];
            _timer.Interval = TimeSpan.FromMilliseconds(_delaysMs[_frameIndex]);
        }

        public void Pause() => _timer.Stop();

        public void Resume()
        {
            if (_frames != null && _frames.Count > 1 && !_timer.IsEnabled && IsVisible)
            {
                _timer.Interval = TimeSpan.FromMilliseconds(_delaysMs[_frameIndex]);
                _timer.Start();
            }
        }

        private void ClearAnimation()
        {
            _timer.Stop();
            _frames = null;
            _delaysMs = null;
            _frameIndex = 0;
        }

        public void Dispose()
        {
            _fadeGeneration++;
            ClearAnimation();
            _image.BeginAnimation(UIElement.OpacityProperty, null);
            _imageOut.BeginAnimation(UIElement.OpacityProperty, null);
            _image.Source = null;
            _imageOut.Source = null;
        }
    }
}
