@{
    Unity = '6000.3.18f1'
    Urp = '17.3.0'
    UpstreamCommit = '17e9198a3cb4c92969775f2d940cd748b14680f6'
    YgoMasterMono = @{
        Name = 'YgoMaster-Linux-Data-v1.zip'
        Url = 'https://github.com/pixeltris/YgoMaster/releases/download/v1.50/YgoMaster-Linux-Data-v1.zip'
        Sha256 = '292e2b91110f6217d5378925dd1c19ddc914c953da79b79dd029e997765ff647'
    }
    Source = @{
        Name = 'uuvr-standalone-17e9198.zip'
        Url = 'https://codeload.github.com/nikescar1/uuvr-standalone/zip/17e9198a3cb4c92969775f2d940cd748b14680f6'
        Sha256 = '522084d012b4f8bf52a84802578c6350d74a22098f1868a93ec0cbbc474ba33b'
    }
    Loader = @{
        Name = 'BepInEx-Unity-IL2CPP-be793-win-x64.zip'
        Url = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'
        Sha256 = '5b63d7d0e92a2448ccd13b738ff95ff1cc1026c6d718555d4df8e6c824953ac4'
    }
    UnityLibraries = @{
        Name = 'unity-libraries-6000.3.18.zip'
        Url = 'https://unity.bepinex.dev/libraries/6000.3.18.zip'
        Sha256 = 'e84bedd41486a682cf3482e7dd029eca950f733b0f193c7d4581eab875adcc9e'
    }
    CorePackages = @(
        @{
            Name = 'il2cppinterop.common.1.6.0-ci.1183.nupkg'
            Url = 'https://nuget.bepinex.dev/v3/package/il2cppinterop.common/1.6.0-ci.1183/il2cppinterop.common.1.6.0-ci.1183.nupkg'
            Sha256 = '88788c8af7cc53567d660184f7177bcab8d416a9580ae5fd352ffbb1bd1072a2'
            Entry = 'lib/netstandard2.0/Il2CppInterop.Common.dll'
        }
        @{
            Name = 'il2cppinterop.runtime.1.6.0-ci.1183.nupkg'
            Url = 'https://nuget.bepinex.dev/v3/package/il2cppinterop.runtime/1.6.0-ci.1183/il2cppinterop.runtime.1.6.0-ci.1183.nupkg'
            Sha256 = '0b5e925614851e103b545bec8a69bf020b8ef8f6641d11dd0c567950c058e099'
            Entry = 'lib/net6.0/Il2CppInterop.Runtime.dll'
        }
        @{
            Name = 'il2cppinterop.harmonysupport.1.6.0-ci.1183.nupkg'
            Url = 'https://nuget.bepinex.dev/v3/package/il2cppinterop.harmonysupport/1.6.0-ci.1183/il2cppinterop.harmonysupport.1.6.0-ci.1183.nupkg'
            Sha256 = '19e7d2ff8357f7fe4ae69f7b20c82b2f5c6d02c0ea68b832723f6ece4eb2cd81'
            Entry = 'lib/net6.0/Il2CppInterop.HarmonySupport.dll'
        }
        @{
            Name = 'terrafx.interop.windows.10.0.22621.2.nupkg'
            Url = 'https://api.nuget.org/v3-flatcontainer/terrafx.interop.windows/10.0.22621.2/terrafx.interop.windows.10.0.22621.2.nupkg'
            Sha256 = '34bd80810e9ea4728830d0565c9603ac62912c97f4401b9ca6945233974cfe9b'
            Entry = 'lib/net6.0/TerraFX.Interop.Windows.dll'
        }
    )
}
