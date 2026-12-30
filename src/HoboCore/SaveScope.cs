using System;

namespace HoboCore;

/// <summary>按存档隔离的存储键：当前 world GUID（= GameManager.saveSystem.backupTarget，和存档文件名 <guid>_ls 一致）。
/// 各插件的 per-save 状态文件都用它做后缀（spells_state_&lt;guid&gt;.txt / alchemy_known_&lt;guid&gt;.json / slots_state_&lt;guid&gt;.txt）。</summary>
public static class SaveScope
{
    public static string WorldKey()
    {
        try
        {
            var gm = Game.GameManager.Instance; var ss = gm != null ? gm.saveSystem : null;
            if (ss != null) { string g = ss.backupTarget.ToString(); if (!string.IsNullOrEmpty(g) && g.Length >= 8) return g; }
        }
        catch { }
        return "default";
    }
}
