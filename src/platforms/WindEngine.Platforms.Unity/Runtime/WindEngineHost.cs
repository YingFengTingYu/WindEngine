using System;
using System.IO;
using UnityEngine;
using WindEngine.Assets;

namespace WindEngine.Platforms.Unity;

[RequireComponent(typeof(Camera))]
public abstract class WindEngineHost : MonoBehaviour
{
    private UnityGraphicsDriver driver;
    private UnityDesktopInput input;
    private UnityAudioDevice audioDevice;
    private IAssetStorage installation;
    private Texture2D cursorTexture;
    private App game;
    public RenderTexture FrameTexture => driver?.ScreenTarget;
    private int width, height;
    protected virtual int LogicalWidth => 960;
    protected virtual int LogicalHeight => 540;
    protected abstract App CreateGame(AppHostServices services);
    protected virtual IAssetStorage OpenInstallation()
    {
        if (Application.isEditor)
            return new LooseAssetStorage(Path.GetFullPath(Path.Combine(Application.dataPath, "../BuildData/wind-assets")));
        return new ContentArchive(Path.Combine(Application.streamingAssetsPath, "WindEngine", "Game.content"));
    }
    protected virtual void Start()
    {
        try
        {
            installation = OpenInstallation();
            var storage = GameStorage.InDirectory(Application.persistentDataPath);
            driver = new UnityGraphicsDriver();
            input = new UnityDesktopInput();
            audioDevice = new UnityAudioDevice(gameObject);
            var services = new AppHostServices(driver, input, new UserDataRegistry(storage.UserData), SetCursor, input, audioDevice)
            { Storage = storage, InstalledAssets = installation, SystemLanguageProvider = () => System.Globalization.CultureInfo.CurrentUICulture.Name };
            game = CreateGame(services);
            Resize();
            game.Initialize();
        }
        catch (Exception error)
        {
            enabled = false;
            throw DisposalBatch.Preserve(error, Close);
        }
    }
    private void SetCursor(CursorRequest request)
    {
        Texture2D next = null;
        if (!request.Png.IsEmpty)
        {
            next = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(next, request.Png.ToArray())) { Destroy(next); throw new InvalidDataException("Invalid cursor PNG."); }
        }
        UnityEngine.Cursor.SetCursor(next, new UnityEngine.Vector2(request.HotSpotX, request.HotSpotY), CursorMode.Auto);
        Destroy(cursorTexture);
        cursorTexture = next;
    }
    private void Resize()
    {
        width = driver.BackBufferWidth; height = driver.BackBufferHeight;
        game.Resize(width, height, LogicalWidth, LogicalHeight);
    }
    protected virtual void Update()
    {
        if (game == null) return;
        try
        {
            if (Screen.width != width || Screen.height != height) Resize();
            input.Sample();
            game.Tick(TimeSpan.FromSeconds(Time.unscaledDeltaTime));
            if (game.ExitRequested) { enabled = false; Application.Quit(); }
        }
        catch (Exception error)
        {
            enabled = false;
            throw DisposalBatch.Preserve(error, Close);
        }
    }
    private void OnApplicationFocus(bool focus) => game?.SetActive(focus);
    protected virtual void OnDestroy() => Close();
    private void Close()
    {
        var cleanup = new DisposalBatch();
        cleanup.Dispose(game);
        game = null;
        cleanup.Dispose(driver);
        driver = null;
        cleanup.Dispose(audioDevice);
        audioDevice = null;
        cleanup.Dispose(installation as IDisposable);
        installation = null;
        if (cursorTexture)
        {
            cleanup.Run(() => UnityEngine.Cursor.SetCursor(null, default, CursorMode.Auto));
            Destroy(cursorTexture);
            cursorTexture = null;
        }
        cleanup.ThrowIfFailed();
    }
}
