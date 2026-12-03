import React, { useEffect, useState } from "react";
import {
  Add24Regular,
  FolderOpen24Regular,
  ArrowClockwise24Regular,
  Checkmark24Regular,
  Image24Regular,
  Video24Regular,
  Delete24Regular,
  Speaker224Regular,
  Mic24Regular,
  Color24Regular,
  Play24Regular,
  ArrowFit24Regular,
  FlipHorizontal24Regular,
  Options24Regular,
} from "@fluentui/react-icons";
import { api, bridge } from "./api.js";
import { FluentSelect, FluentRange, FluentNumber, FluentColor } from "./FluentControls.jsx";

export function wallpaperAsset(id, role = "preview") {
  return bridge
    ? `${bridge.origin}api/wallpapers/asset?token=${bridge.token}&id=${encodeURIComponent(id)}&role=${role}`
    : "";
}
const names = {
  image: "图片",
  video: "视频动态",
  scene: "场景动态",
  web: "网页互动",
};
function Thumbnail({ wallpaper }) {
  return (
    <div className="wallpaper-thumbnail">
      {wallpaper.kind === "video" && !wallpaper.hasPreview ? (
        <video
          key={wallpaper.id}
          className="wallpaper-video-thumb"
          muted
          playsInline
          preload="metadata"
          src={wallpaperAsset(wallpaper.id, "media")}
          onLoadedMetadata={(e) => {
            e.currentTarget.currentTime = Math.min(
              0.1,
              e.currentTarget.duration / 2 || 0.1,
            );
          }}
          onSeeked={(e) => e.currentTarget.pause()}
        />
      ) : (
        <img
          key={wallpaper.id}
          loading="lazy"
          src={wallpaperAsset(wallpaper.id)}
          alt=""
          onError={(e) => {
            e.currentTarget.hidden = true;
          }}
        />
      )}
      <span className="wallpaper-thumbnail-fallback">
        {wallpaper.kind === "video" ? <Video24Regular /> : <Image24Regular />}
      </span>
    </div>
  );
}
function PropertyRow({ icon: Icon, label, children }) {
  return (
    <label className="wallpaper-property-row">
      <Icon />
      <span>{label}</span>
      <div>{children}</div>
    </label>
  );
}
function PropertyRange({ icon, label, value, min = 0, max = 100, change }) {
  return (
    <PropertyRow icon={icon} label={label}>
      <FluentRange
        aria-label={label}
        min={min}
        max={max}
        value={value}
        onChange={(e) => change(Number(e.target.value))}
      />
      <FluentNumber
        aria-label={label + "数值"}
        min={min}
        max={max}
        value={value}
        commit={change}
      />
    </PropertyRow>
  );
}
export function Wallpapers({ host }) {
  const [library, S] = useState({ items: [] }),
    [busy, B] = useState("load"),
    [error, E] = useState(""),
    [message, M] = useState(""),
    [selection, Select] = useState(null),
    [details, Details] = useState(null),
    [drafts, Drafts] = useState({});
  const current = host.state.applied ? host.state.config.wallpaperId || "default" : null;
  const selected = library.items.find((w) => w.id === selection);
  const options = selected && drafts[selected.id];
  const capabilities = details?.id === selection ? details.capabilities : null;
  async function reload() {
    try {
      const data = await api("wallpapers");
      S(data);
      return data;
    } catch (e) {
      E(e.message);
    } finally {
      B("");
    }
  }
  useEffect(() => {
    reload();
  }, []);
  useEffect(() => {
    if (
      host.connected &&
      library.items.length &&
      !library.items.some((w) => w.id === selection)
    )
      Select(
        library.items.find((w) => w.id === host.state.config.wallpaperId)?.id || library.items[0].id,
      );
  }, [library.items, current, selection, host.connected]);
  useEffect(() => {
    if (!selection) return;
    let cancelled = false;
    Details(null);
    api("wallpapers/details?id=" + encodeURIComponent(selection))
      .then((data) => {
        if (cancelled) return;
        Details({ ...data, id: selection });
        Drafts((old) =>
          old[selection] ? old : { ...old, [selection]: data.options },
        );
      })
      .catch((e) => {
        if (!cancelled) E(e.message);
      });
    return () => {
      cancelled = true;
    };
  }, [selection]);
  function patch(values) {
    Drafts((old) => ({
      ...old,
      [selection]: { ...old[selection], ...values },
    }));
    M("");
  }
  async function action(path, body = {}) {
    B(path);
    E("");
    M("");
    try {
      const r = await api("wallpapers/" + path, body);
      if (r.library) S(r.library);
      else if (r.items) S(r);
      else await reload();
      if (r.wallpaper) Select(r.wallpaper.id);
      if (path === "scan")
        M(
          r.added ? `已导入最近一批 ${r.added} 个壁纸` : "最近一批壁纸已在库中",
        );
      if (path === "import-folder" && r.result)
        M(
          `新增 ${r.result.added} 张，更新 ${r.result.updated} 张${r.result.skipped ? `，跳过 ${r.result.skipped} 项` : ""}`,
        );
      if (path === "select") {
        host.change({ wallpaperId: body.id });
        M("已应用到桌面");
      }
    } catch (e) {
      E(e.message);
    } finally {
      B("");
    }
  }
  return (
    <section className="wallpaper-library">
      <div className="wallpaper-catalog">
        <header className="wallpaper-catalog-header">
          <div className="wallpaper-catalog-heading">
            <h2>壁纸库</h2>
            <span>{library.items.length} 项</span>
          </div>
          <div className="wallpaper-library-actions">
            <button
              className="primary"
              disabled={!!busy}
              onClick={() => action("import")}
            >
              <Add24Regular />
              导入壁纸
            </button>
            <button disabled={!!busy} onClick={() => action("import-folder")}>
              <FolderOpen24Regular />
              导入文件夹
            </button>
            <button disabled={!!busy} onClick={() => action("scan")}>
              <ArrowClockwise24Regular />
              读取最近下载
            </button>
          </div>
        </header>
        <div className="wallpaper-catalog-scroll">
          {busy === "load" && (
            <p className="wallpaper-library-message">正在读取壁纸…</p>
          )}
          <div
            className="wallpaper-library-grid"
            role="listbox"
            aria-label="壁纸库"
          >
            {library.items.map((w) => (
              <button
                type="button"
                role="option"
                aria-selected={selection === w.id}
                aria-label={"选择壁纸 " + w.name}
                key={w.id}
                className={
                  "wallpaper-card " +
                  (selection === w.id ? "wallpaper-selected" : "")
                }
                onClick={() => {
                  Select(w.id);
                  E("");
                  M("");
                }}
              >
                <Thumbnail wallpaper={w} />
                <span className="wallpaper-card-name" title={w.name}>
                  {w.name}
                </span>
                {current === w.id && (
                  <span
                    className="wallpaper-applied-mark"
                    title="正在使用"
                    aria-label="正在使用"
                  >
                    <Checkmark24Regular />
                  </span>
                )}
                {!w.available && (
                  <span className="wallpaper-missing">文件不可用</span>
                )}
              </button>
            ))}
          </div>
        </div>
        <div className="wallpaper-library-status" aria-live="polite">
          {error ? (
            <span role="alert" className="wallpaper-error">
              {error}
            </span>
          ) : (
            <span role="status">{message || "选择壁纸，在右侧调整并应用"}</span>
          )}
        </div>
      </div>
      <aside className="wallpaper-properties" aria-label="壁纸属性">
        <div className="wallpaper-properties-heading">
          <h2>属性</h2>
          <span />
        </div>
        {selected ? (
          <>
            <div className="wallpaper-properties-scroll">
              <div className="wallpaper-detail-preview">
                <Thumbnail wallpaper={selected} />
              </div>
              <h3 className="wallpaper-detail-title">{selected.name}</h3>
              <p className="wallpaper-detail-meta">
                {names[selected.kind]} · {selected.source}
                {current === selected.id ? " · 正在使用" : ""}
              </p>
              {!selected.available && (
                <p className="wallpaper-error">
                  原文件已移动或删除，请重新导入。
                </p>
              )}
              {host.state.nativePlayer&&["scene","web"].includes(selected.kind)&&<p className="wallpaper-error">独立播放器试验仅支持图片和视频。</p>}
              {options && capabilities ? (
                <div className="wallpaper-property-fields">
                  {capabilities.audio && (
                    <PropertyRow icon={Mic24Regular} label="音频监听">
                      <input
                        type="checkbox"
                        aria-label="音频监听"
                        checked={options.audioProcessing}
                        onChange={(e) =>
                          patch({ audioProcessing: e.target.checked })
                        }
                      />
                    </PropertyRow>
                  )}
                  {capabilities.scheme && (
                    <PropertyRow
                      icon={Color24Regular}
                      label={
                        selected.kind === "image" ? "背景颜色" : "主题配色"
                      }
                    >
                      <FluentColor
                        aria-label="主题配色"
                        value={options.schemeColor}
                        onChange={(e) => patch({ schemeColor: e.target.value })}
                      />
                    </PropertyRow>
                  )}
                  {capabilities.rate && (
                    <PropertyRange
                      icon={Play24Regular}
                      label="播放速度"
                      min={10}
                      max={200}
                      value={options.rate}
                      change={(rate) => patch({ rate })}
                    />
                  )}
                  {capabilities.volume && (
                    <PropertyRange
                      icon={Speaker224Regular}
                      label="音量"
                      value={options.volume}
                      change={(volume) => patch({ volume })}
                    />
                  )}
                  {capabilities.alignment && (
                    <PropertyRow icon={ArrowFit24Regular} label="对齐方式">
                      <FluentSelect
                        aria-label="对齐方式"
                        value={options.alignment}
                        onChange={(e) =>
                          patch({ alignment: Number(e.target.value) })
                        }
                      >
                        <option value={0}>覆盖</option>
                        <option value={1}>居中</option>
                        <option value={2}>拉伸</option>
                        <option value={3}>适应</option>
                      </FluentSelect>
                    </PropertyRow>
                  )}
                  {capabilities.flip && (
                    <PropertyRow
                      icon={FlipHorizontal24Regular}
                      label="水平翻转"
                    >
                      <input
                        aria-label="水平翻转"
                        type="checkbox"
                        checked={options.flip}
                        onChange={(e) => patch({ flip: e.target.checked })}
                      />
                    </PropertyRow>
                  )}
                  {capabilities.filter && (
                    <PropertyRow icon={Image24Regular} label="图片滤镜">
                      <FluentSelect
                        aria-label="图片滤镜"
                        value={options.filter}
                        onChange={(e) => patch({ filter: e.target.value })}
                      >
                        <option value="none">无</option>
                        <option value="grayscale">黑白</option>
                        <option value="warm">暖色</option>
                        <option value="cool">冷色</option>
                      </FluentSelect>
                    </PropertyRow>
                  )}
                  {capabilities.color && (
                    <>
                      <PropertyRow icon={Options24Regular} label="显示颜色选项">
                        <input
                          aria-label="显示颜色选项"
                          type="checkbox"
                          checked={options.colorEnabled}
                          onChange={(e) =>
                            patch({ colorEnabled: e.target.checked })
                          }
                        />
                      </PropertyRow>
                      {options.colorEnabled && (
                        <div className="wallpaper-color-fields">
                          <PropertyRange
                            icon={Color24Regular}
                            label="亮度"
                            value={options.brightness}
                            change={(brightness) => patch({ brightness })}
                          />
                          <PropertyRange
                            icon={Color24Regular}
                            label="对比度"
                            value={options.contrast}
                            change={(contrast) => patch({ contrast })}
                          />
                          <PropertyRange
                            icon={Color24Regular}
                            label="饱和度"
                            value={options.saturation}
                            change={(saturation) => patch({ saturation })}
                          />
                          <PropertyRange
                            icon={Color24Regular}
                            label="色相"
                            value={options.hue}
                            change={(hue) => patch({ hue })}
                          />
                        </div>
                      )}
                    </>
                  )}
                </div>
              ) : (
                <p className="wallpaper-property-loading">正在读取属性…</p>
              )}
            </div>
            <footer className="wallpaper-property-footer">
              <button
                className="primary wallpaper-apply"
                disabled={
                  !!busy || !selected.available || !options || !capabilities || (host.state.nativePlayer&&["scene","web"].includes(selected.kind))
                }
                onClick={() => action("select", { id: selected.id, options })}
              >
                {busy === "select" ? "正在应用…" : "应用"}
              </button>
              <button
                className="wallpaper-forget"
                disabled={
                  !!busy || selected.id === "default" || selected.id === current
                }
                onClick={() => action("forget", { id: selected.id })}
                title="仅移除导入记录，保留原文件"
                aria-label="移除选中壁纸记录"
              >
                <Delete24Regular />
              </button>
            </footer>
          </>
        ) : (
          <div className="wallpaper-properties-empty">选择一张壁纸查看属性</div>
        )}
      </aside>
    </section>
  );
}
