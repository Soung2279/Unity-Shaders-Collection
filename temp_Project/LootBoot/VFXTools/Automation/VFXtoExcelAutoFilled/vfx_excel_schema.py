# -*- coding: utf-8 -*-
"""Effect.xls schema-based columns. Header rows: label=0, type=2, key=3."""
import math

ALIASES = {'ID': 'id', 'Name': 'name', 'Res': 'resource', 'Type': 'vfxType',
           'Range': 'rangeSize', 'Scale': 'scaleFactor', 'PosType': 'attachPoint',
           'DirType': 'rotationRule', 'SoundID': 'soundId', 'IsHit': 'isHit',
           'IsShock': 'isShock', 'ShockLateTime': 'shockLateTime'}


def read_schema(ws):
    columns, seen = [], set()
    for col in range(ws.ncols):
        key = str(ws.cell_value(3, col)).strip()
        label = str(ws.cell_value(0, col)).strip()
        if not key and label == '备注':
            key = 'remark'
        if not key:
            continue
        if key.lower() in seen:
            raise ValueError(f'表头字段重复：{key}')
        seen.add(key.lower())
        columns.append({'key': key, 'label': label or key,
                        'type': str(ws.cell_value(2, col)).strip().lower() or 'string', 'column': col})
    for required in ('ID', 'Name', 'Res', 'Type'):
        if required.lower() not in seen:
            raise ValueError(f'表头缺少必要字段：{required}')
    return columns


def column_index(ws, key):
    return next(c['column'] for c in read_schema(ws) if c['key'].lower() == key.lower())


def cell_text(value):
    return str(int(value)) if isinstance(value, float) and value.is_integer() else str(value)


def read_row_data(ws, row):
    result = {'rowIndex': str(row + 1), 'extraFields': []}
    for column in read_schema(ws):
        value = cell_text(ws.cell_value(row, column['column']))
        alias = ALIASES.get(column['key'], column['key'])
        if alias in ALIASES.values() or alias == 'remark':
            result[alias] = value
        else:
            result['extraFields'].append(dict(column, value=value))
    return result


def typed_value(value, column):
    kind, key = column['type'], column['key']
    if kind == 'bool':
        if value in (None, ''):
            return 0
        if str(value).lower() in ('true', 'false'):
            return int(str(value).lower() == 'true')
        if str(value) not in ('0', '1'):
            raise ValueError(f'{key} 只能为 0 或 1。')
        return int(value)
    if kind in ('int', 'long', 'short', 'byte', 'float', 'double'):
        if value in (None, ''):
            return 0 if key == 'ShockLateTime' else ''
        try:
            number = float(value)
            if not math.isfinite(number):
                raise ValueError()
            if kind not in ('float', 'double'):
                integer = int(str(value))  # Avoid rounding large integers through float.
                number = integer
            if key == 'ShockLateTime' and number < 0:
                raise ValueError()
            return number
        except (ValueError, TypeError, OverflowError):
            raise ValueError(f'{key} 的值不符合类型 {kind} 或数值范围。')
    return '' if value is None else value


def build_row_values(data, ws, append=False):
    extras = {item['key']: item.get('value', '') for item in data.get('extraFields', [])}
    values = []
    for column in read_schema(ws):
        key = column['key']
        alias = ALIASES.get(key, key)
        if key in extras:
            value = extras[key]
        elif alias in data:
            value = data[alias]
        elif append:
            value = 0 if column['type'] == 'bool' else ''
        else:
            continue  # Partial updates preserve every omitted cell.
        values.append((column['column'], typed_value(value, column)))
    return values
