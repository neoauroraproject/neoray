# Neoray UI Spec

## Tokens

| Token | Value |
|-------|--------|
| Background | `#F7F8FA` |
| Card | `#FFFFFF` |
| Accent | `#2B7FFF` |
| Pulse | `#FF5A6A` |
| Signal | `#34C759` |
| Text | `#1C1C1E` |
| Muted | `#8E8E93` |
| Radius LG | 28 |
| Radius MD | 18 |

## Motion

| Name | Duration |
|------|----------|
| micro | 120ms |
| short | 200ms |
| medium | 320ms |
| page | 400ms |

Easing: cubic-out for entrances. Map marker uses continuous scale/opacity pulse (~30fps timer).

## Screens

1. **Home / VPN** — dotted map, PROXY|TUN, connect capsule, IP row, bottom dock  
2. **Servers** — import links/sub, searchable node cards  
3. **Routes** — three big modes + quick rules  
4. **Speed Test** — gauge + Start/Cancel  
5. **Tools** — asset download, core log  
6. **Settings** — left nav sections (General, DNS, Core, Update, …)

## Dock

Servers · Home · Routes · Speed · Tools  
Settings via header gear.
