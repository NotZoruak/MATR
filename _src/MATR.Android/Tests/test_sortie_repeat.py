"""使用真实 MaaFramework 调试控制器检查次数限制，不操作游戏。"""
import ctypes as c
import json
import os
from pathlib import Path

root = Path(__file__).resolve().parents[3]
work = root / 'temp/sortie-repeat-regression'
(work / 'pipeline').mkdir(parents=True, exist_ok=True)
os.add_dll_directory(str(root / 'runtimes/win-x64/native'))
lib = c.CDLL(str(root / 'runtimes/win-x64/native/MaaFramework.dll'))

def bind(name, result, *args):
    fn = getattr(lib, name)
    fn.restype = result
    fn.argtypes = list(args)
    return fn

ptr, text, number, flag = c.c_void_p, c.c_char_p, c.c_int64, c.c_uint8
create_resource = bind('MaaResourceCreate', ptr)
load = bind('MaaResourcePostBundle', number, ptr, text)
resource_wait = bind('MaaResourceWait', c.c_int32, ptr, number)
create_controller = bind('MaaCustomControllerCreate', ptr, ptr, ptr)
set_image = bind('MaaImageBufferSetEncoded', flag, ptr, ptr, c.c_uint64)
set_string = bind('MaaStringBufferSet', flag, ptr, text)
one_arg = c.CFUNCTYPE(flag, ptr)
two_args = c.CFUNCTYPE(flag, ptr, ptr)
features_type = c.CFUNCTYPE(c.c_uint64, ptr)
connected_callback = one_arg(lambda arg: 1)
uuid_callback = two_args(lambda arg, buffer: set_string(buffer, b'regression-only'))
features_callback = features_type(lambda arg: 0)
image_bytes = (root / 'assets/resource/logo/MATR.png').read_bytes()
image_buffer = c.create_string_buffer(image_bytes)
screen_callback = two_args(lambda arg, buffer: set_image(buffer, image_buffer, len(image_bytes)))
class ControllerCallbacks(c.Structure):
    _fields_ = [(name, ptr) for name in ('connect','connected','request_uuid','get_features','start_app','stop_app','screencap','click','swipe','touch_down','touch_move','touch_up','click_key','input_text','key_down','key_up','scroll','relative_move','shell','inactive','get_info')]
callbacks = ControllerCallbacks()
for name, callback in (('connect',connected_callback),('connected',connected_callback),('request_uuid',uuid_callback),('get_features',features_callback),('screencap',screen_callback)):
    setattr(callbacks,name,c.cast(callback,ptr))
connect = bind('MaaControllerPostConnection', number, ptr)
controller_wait = bind('MaaControllerWait', c.c_int32, ptr, number)
create_tasker = bind('MaaTaskerCreate', ptr)
bind_resource = bind('MaaTaskerBindResource', flag, ptr, ptr)
bind_controller = bind('MaaTaskerBindController', flag, ptr, ptr)
post = bind('MaaTaskerPostTask', number, ptr, text, text)
wait = bind('MaaTaskerWait', c.c_int32, ptr, number)
callback_type = c.CFUNCTYPE(None, ptr, text, text, ptr)
add_sink = bind('MaaTaskerAddContextSink', number, ptr, callback_type, ptr)
destroy_tasker = bind('MaaTaskerDestroy', None, ptr)
destroy_resource = bind('MaaResourceDestroy', None, ptr)
destroy_controller = bind('MaaControllerDestroy', None, ptr)

register_action = bind("MaaResourceRegisterCustomAction", flag, ptr, text, ptr, ptr)
get_hits = bind("MaaContextGetHitCount", flag, ptr, text, ptr)
get_data = bind("MaaContextGetNodeData", flag, ptr, text, ptr)
create_string = bind("MaaStringBufferCreate", ptr)
read_string = bind("MaaStringBufferGet", text, ptr)
destroy_string = bind("MaaStringBufferDestroy", None, ptr)
action_type = c.CFUNCTYPE(flag, ptr, number, text, text, text, number, ptr, ptr)

def verify_rounds(file, entry, counter, finish, completed_node, game_entry):
    fragment = json.loads((root / 'assets/resource/android/tasks' / file).read_bytes())
    for count in (1, 3, 7):
        overrides = fragment['task'][0]['pipeline_override']
        names = (entry, counter, finish, completed_node)
        nodes = {name: dict(overrides[name]) for name in names}
        nodes[counter]['max_hit'] = count
        reports = []
        # 异去先在战斗结算时记圈，再确认返回地域选择画面。
        report_node = completed_node
        if completed_node == 'S_IsIsekaiRegionEnd':
            sortie = json.loads((root / 'assets/resource/base/pipeline/Sortie.json').read_bytes())
            report_node = 'S_IsIsekaiBattleEnd'
            nodes[report_node] = {'next': sortie[report_node]['next']}
            assert 'action' not in nodes[completed_node]
        nodes[report_node].setdefault('action', {'type': 'Custom', 'custom_action': 'MatrReportRound',
                                                   'custom_action_param': {'counter': counter}})
        @action_type
        def report(context, task_id, node, name, params, recognition_id, box, arg):
            key = json.loads(params)['counter'].encode()
            hits = c.c_uint64()
            buf = create_string()
            try:
                if get_hits(context, key, c.byref(hits)) and get_data(context, key, buf):
                    reports.append((hits.value, json.loads(read_string(buf)).get('max_hit')))
            finally:
                destroy_string(buf)
            return 1
        # 用空操作代替实际出阵，保留真实完成与计数流程。
        nodes[game_entry] = {'next': [report_node]}
        for node in nodes.values():
            node.update(pre_delay=0, post_delay=0, rate_limit=0)
        (work / 'pipeline/test.json').write_text(json.dumps(nodes, ensure_ascii=False), encoding='utf-8')
        resource = create_resource()
        assert register_action(resource, b"MatrReportRound", report, None)
        assert resource_wait(resource, load(resource, str(work).encode())) == 3000
        controller = create_controller(c.byref(callbacks), None)
        assert controller_wait(controller, connect(controller)) == 3000
        tasker = create_tasker()
        assert bind_resource(tasker, resource) and bind_controller(tasker, controller)
        completed = []
        @callback_type
        def sink(handle, message, details, arg):
            if message == b'Node.Action.Succeeded':
                event = json.loads(details)
                if event.get('name') == completed_node:
                    completed.append(event['name'])
        add_sink(tasker, sink, None)
        result = wait(tasker, post(tasker, entry.encode(), b'{}'))
        assert result == 3000, ("任务应正常完成", result)
        assert reports == [(i, count) for i in range(1, count + 1)], reports
        assert len(completed) == count, (count, len(completed), result)
        if count == 3 and completed_node == 'HK_TerminateRound':
            # 同一运行器先模拟提前结束，再启动新任务，检查计数从头开始。
            reports.clear()
            stop = json.dumps({game_entry: {"next": [finish]}}).encode()
            assert wait(tasker, post(tasker, entry.encode(), stop)) == 3000
            assert reports == []
            patch = json.dumps({counter: {"max_hit": 99}}).encode()
            assert wait(tasker, post(tasker, entry.encode(), patch)) == 3000
            assert reports == [(i, 99) for i in range(1, 100)], reports
        destroy_tasker(tasker)
        destroy_controller(controller)
        destroy_resource(resource)
        print(f'{game_entry} 次数 {count}：实际完成 {len(completed)} 圈', flush=True)

verify_rounds('sortie.json', 'MatrAndroidSortieEntry', 'MatrAndroidSortieRunRound',
              'MatrAndroidSortieFinish', 'S_CompleteRound', 'Sortie')
verify_rounds('sortie.json', 'MatrAndroidSortieEntry', 'MatrAndroidSortieRunRound',
              'MatrAndroidSortieFinish', 'S_IsIsekaiRegionEnd', 'Sortie')
verify_rounds('flower-brush.json', 'MatrAndroidFlowerEntry', 'MatrAndroidFlowerRound',
              'MatrAndroidFlowerFinish', 'FB_EndCurrentSwordIteration', 'FlowerBrush')

for end in (
    'HK_TerminateRound', 'HE_TerminateRound', 'RB_TerminateRound', 'HP_TerminateRound',
    'HP_RoundReturned',
    'U_ContinueNextRoundDone', 'U_EndAfterReturnHome', 'EC_TerminateRound', 'EC_RoundComplete',
    'TT_CheckRoundComplete', 'TT_VerifyNonTargetSilhouettePopup',
):
    verify_rounds('activity.json', 'MatrAndroidActivityEntry', 'MatrAndroidActivityRound',
                  'MatrAndroidActivityFinish', end, 'Activity')

fragment = json.loads((root / 'assets/resource/android/tasks/sortie.json').read_bytes())
# 使用真实返回栈，模拟弹窗消失后恢复调用方。重复进入结束动作即表示回跳残留。
pipeline = root / 'assets/resource/base/pipeline'
interruption = json.loads((pipeline / 'Interruption.json').read_bytes())
entry = 'IsTrainingApplication'
check = 'CheckTrainingApplicationWithoutReward'
done = 'TrainingApplicationDone'
confirm = 'ClickTrainingApplication'
cancel = 'CancelTrainingApplication'
checks = json.loads((pipeline / 'Sortie.json').read_bytes())['S_IsResourcePoint']['recognition']['param']['any_of']
expected_training = {
    **checks[0],
    'recognition': {
        **checks[0]['recognition'],
        'param': {
            **checks[0]['recognition']['param'],
            # 中断链独立使用 0.9 阈值，避免资源点图标误触发。
            'threshold': [0.9],
        },
    },
    'next': [check, done],
}
assert interruption[entry] == expected_training
assert interruption[check]['recognition'] == checks[1]['recognition']
assert interruption[check]['inverse'] is True
assert interruption[check]['next'] == [confirm, cancel]
assert interruption[done] == {}
assert entry not in fragment['task'][0]['pipeline_override']
callers = []
for path in pipeline.glob('*.json'):
    for name, data in json.loads(path.read_bytes()).items():
        targets = []
        for field in ('next', 'on_error'):
            value = data.get(field, [])
            targets.extend(value if isinstance(value, list) else [value])
        for target in targets:
            if isinstance(target, dict):
                target = target['name']
            if target.endswith(']' + entry) or target == entry:
                assert target == '[JumpBack]' + entry, (path, name)
                callers.append(name)
assert {'TF_Hub', 'S_IsResourcePoint', 'EC_IsResourcePoint', 'U_IsResourcePoint'} <= set(callers)

clicks = []
click_type = c.CFUNCTYPE(flag, c.c_int32, c.c_int32, ptr)
click_callback = click_type(lambda x, y, arg: clicks.append((x, y)) or 1)
callbacks.click = c.cast(click_callback, ptr)

def check_return(android, show_confirm, show_cancel, reward=False):
    nodes = {key: dict(interruption[key]) for key in (entry, check, done, confirm, cancel)}
    if android:
        nodes[check].update(fragment['task'][0]['pipeline_override'][check])
    # 模拟文字命中与未命中，保留实际的反向识别和分支顺序。
    nodes[check]['recognition'] = {'type': 'DirectHit'} if reward else {
        'type': 'ColorMatch', 'param': {'roi': [0, 0, 1, 1], 'lower': [0, 0, 0], 'upper': [255, 255, 255], 'count': 100}}
    for key, visible in ((entry, True), (confirm, show_confirm), (cancel, show_cancel)):
        nodes[key].update(recognition={'type': 'DirectHit'}, inverse=not visible, max_hit=1)
    for key in (check, confirm):
        assert nodes[key]['on_error'] == [done]
        nodes[key]['timeout'] = 100
    nodes['Caller'] = {'next': ['[JumpBack]' + entry, 'RoundDone']}
    nodes['RoundDone'] = {}
    for data in nodes.values():
        data.update(pre_delay=0, post_delay=0, repeat_delay=0, rate_limit=10)
    (work / 'pipeline/test.json').write_text(json.dumps(nodes), encoding='utf-8')
    clicks.clear()
    actions = []
    @callback_type
    def record(handle, message, details, arg):
        if message == b'Node.Action.Succeeded':
            actions.append(json.loads(details)['name'])
    resource = create_resource()
    assert resource_wait(resource, load(resource, str(work).encode())) == 3000
    controller = create_controller(c.byref(callbacks), None)
    assert controller_wait(controller, connect(controller)) == 3000
    tasker = create_tasker()
    assert bind_resource(tasker, resource) and bind_controller(tasker, controller)
    add_sink(tasker, record, None)
    result = wait(tasker, post(tasker, b'Caller', b'{}'))
    destroy_tasker(tasker)
    destroy_controller(controller)
    destroy_resource(resource)
    if reward:
        expected = ['Caller', entry, done, 'RoundDone']
        assert not clicks, clicks
    else:
        expected = ['Caller', entry, check] + ([confirm] if show_confirm else [])
        expected += [cancel if show_cancel else done, 'RoundDone']
        assert len(clicks) == (1 if android else 10) + show_confirm + show_cancel, clicks
    assert result == 3000 and actions == expected, (result, actions, expected)

for android in (False, True):
    check_return(android, False, False, reward=True)
    for show_confirm in (False, True):
        for show_cancel in (False, True):
            check_return(android, show_confirm, show_cancel)
print(f'已检查 {len(callers)} 个入口，桌面与安卓共 10 组修行申请分支及回跳测试通过')
