return {
    schema = 1,
    revision = "base",

    -- 热更补丁示例。所有字段都可省略，省略即沿用 JSON 基础配置。
    -- 数值上限由 RunState.Validate 把关，越界补丁会被拒绝并回退到上一份有效配置。

    -- startingGold = 21,
    -- startingHealth = 26,

    -- units = {
    --     scout = { damage = 11, interval = 0.50 },
    --     chanter = { traitPower = 22 },
    -- },

    -- enemies = {
    --     spitter = { health = 64, range = 2.3 },
    --     brute = { armor = 20 },
    -- },

    -- waves = {
    --     [1] = { clearGold = 9, roster = { runner = 6 } },
    --     [8] = { healthScale = 1.4 },
    -- },
}
