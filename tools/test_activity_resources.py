"""验证活动公共流程的可达性、策略组合与任务隔离。"""

import copy
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
ACTIVITIES = dict(zip(
    ['Underground', 'RegimentBattle', 'Hanapai', 'HyakkiEnhance', 'Hyakki', 'EdoCastle', 'TacticalTraining'],
    ['U_', 'RB_', 'HP_', 'HE_', 'HK_', 'EC_', 'TT_']))


def merge(base, patch):
    for key, value in patch.items():
        if isinstance(value, dict) and isinstance(base.get(key), dict):
            merge(base[key], value)
        else:
            base[key] = copy.deepcopy(value)
    return base


class ActivityResourcesTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.interface = json.loads((ROOT / 'assets/interface.json').read_text(encoding='utf-8'))
        cls.nodes = {}
        for path in (ROOT / 'assets/resource/base/pipeline').glob('*.json'):
            cls.nodes.update(json.loads(path.read_text(encoding='utf-8')))

    def test_drag_failure_returns_to_team_check(self):
        """换位失败由空操作接住，回跳后再识别，不能直接重复拖拽。"""
        for name in ('SP_DragCaptain', 'E_FlowerIsTeamSelectAfterRecord'):
            self.assertEqual([312, 107, 636, 604], self.nodes[name]['post_wait_freezes']['target'])
        self.assertEqual(['SP_ReturnToTeamCheck'], self.nodes['SP_DragCaptain']['on_error'])
        self.assertEqual({'desc'}, set(self.nodes['SP_ReturnToTeamCheck']))
        callers = [node['next'] for node in self.nodes.values()
                   if any(item.endswith('SP_DragCaptain') for item in node.get('next', []) if isinstance(item, str))]
        self.assertTrue(callers)
        for route in callers:
            self.assertIn('[JumpBack]SP_DragCaptain', route)
        self.assertEqual(['E_FlowerBattleHub'], self.nodes['E_FlowerIsTeamSelectAfterRecord']['on_error'])

    def effective(self, entry, selections):
        """按界面协议合并所选分支，未选活动的保存值不得生效。"""
        task = next(task for task in self.interface['task'] if task['entry'] == entry)
        result = merge(copy.deepcopy(self.nodes), task.get('pipeline_override', {}))

        selections = dict(selections)
        if '选择活动' in selections:
            selections['选择活动'] = next(case['name'] for case in self.interface['option']['选择活动']['cases']
                if case['name'] == selections['选择活动'] or case['pipeline_override']['Activity']['next'] == [selections['选择活动']])

        def apply(name):
            option = self.interface['option'][name]
            cases = option.get('cases', [])
            selected = selections.get(name, option.get('default_case', cases[0]['name'] if cases else None))
            if option.get('type') == 'checkbox':
                names = [''] if selected is True else [] if selected is False else selected or []
            else:
                names = [selected]
            for case in cases:
                if case['name'] not in names:
                    continue
                merge(result, case.get('pipeline_override', {}))
                for child in case.get('option', []):
                    apply(child)
        for name in task['option']:
            apply(name)
        return result

    def test_fatigue_does_not_require_captain(self):
        for entry, prefix in ACTIVITIES.items():
            page = self.nodes[prefix + 'IsTeamSelect']
            route = page['next']
            self.assertEqual('E_CheckTimerExpired', route[0])
            self.assertIn('[JumpBack]SP_SelectTeam', route)
            if prefix == 'TT_':
                self.assertNotIn('SP_EnableAutoMarch', route)
                route = self.nodes['TT_CaptainHub']['next']
            else:
                self.assertLess(route.index('[JumpBack]SP_SelectTeam'), route.index('SP_DisableAutoMarch'))
                self.assertLess(route.index('SP_ClickAutoMarchConfirm'), route.index('[JumpBack]SP_DragCaptain'))
            self.assertEqual(['[JumpBack]SP_DragCaptain', 'SP_FatigueCheck', prefix + 'IsPreSortieConfirm'],
                             route[:3] if prefix == 'TT_' else route[-3:])

    def test_activity_post_sortie_routes(self):
        for entry, prefix in ACTIVITIES.items():
            post = prefix + 'PostSortieHub'
            self.assertEqual([post], self.nodes[prefix + 'IsPreSortieConfirm']['next'])
            route = self.nodes[post]['next']
            self.assertEqual(['AC_CheckDamage', 'AC_CheckEquipment'], route[:2])
            self.assertEqual([prefix + 'DetectWhereAmI'], self.nodes[post]['on_error'])
            for task, options in [(entry, {}), ('Activity', {'选择活动': entry})]:
                nodes = self.effective(task, options)
                self.assertEqual(entry != 'Underground', nodes['SP_ConfirmSortie']['enabled'])
            if entry == 'Underground':
                self.assertEqual(['[JumpBack]U_ConfirmEnterUnderground', 'U_SortieSuccess', 'U_IsPreSortieConfirm'], route[-3:])
            else:
                success = 'EC_ClickEnterBattleDone' if entry == 'EdoCastle' else prefix + 'SortieSuccess'
                self.assertEqual(['[JumpBack]SP_ConfirmSortie', success, prefix + 'IsPreSortieConfirm'], route[-3:])
        for prefix in ['U_', 'RB_']:
            self.assertEqual([1127, 26, 41, 39], self.nodes[prefix + 'CloseImmediateSortiePopup']['action']['param']['target'])

    def test_all_activity_damage_and_equipment_policies(self):
        task = next(task for task in self.interface['task'] if task['entry'] == 'Activity')
        self.assertIn('A_重伤处理', task['option'])
        self.assertIn('A_补充刀装', task['option'])
        for case in self.interface['option']['A_重伤处理']['cases']:
            nodes = merge(copy.deepcopy(self.nodes), case['pipeline_override'])
            enabled = [key for key in ['AC_RepairDamage', 'AC_HakusanDamage', 'AC_StopOnDamagePopup']
                       if nodes[key].get('enabled', True)]
            self.assertEqual(1, len(enabled), case['name'])
            self.assertEqual(case['name'] != '无加速符修刀', nodes['CheckAccel'].get('enabled', True))

    def test_effective_activity_strategy_combinations(self):
        for activity in ACTIVITIES:
            for fatigue in ['无', '刷花', '停止']:
                for captain in [False, True]:
                    nodes = self.effective('Activity', {'选择活动': activity, 'A_疲劳处理': fatigue, 'A_换队长': captain})
                    self.assertEqual(captain, nodes['SP_DragCaptain']['enabled'])
                    self.assertEqual(fatigue != '无', nodes['SP_FatigueCheck']['enabled'])
                    self.assertEqual(fatigue == '停止', nodes['SP_CompleteCurrentTaskAfterFatigue']['enabled'])
            for equipment in [False, True]:
                nodes = self.effective('Activity', {'选择活动': activity, 'A_补充刀装': equipment})
                self.assertEqual(equipment, nodes['AC_SupplyEquipment']['enabled'])
                self.assertEqual(not equipment, nodes['AC_StopOnEquipmentPopup']['enabled'])
            for case in self.interface['option']['A_重伤处理']['cases']:
                nodes = self.effective('Activity', {'选择活动': activity, 'A_重伤处理': case['name']})
                enabled = [key for key in ['AC_RepairDamage', 'AC_HakusanDamage', 'AC_StopOnDamagePopup'] if nodes[key].get('enabled', True)]
                self.assertEqual(1, len(enabled), (activity, case['name']))

    def test_edo_auto_march_overrides_only_strategy_activation(self):
        for enabled in [False, True]:
            nodes = self.effective('Activity', {'选择活动': 'EdoCastle', 'EC_手动行动策略': '激进', 'A_自动行军': enabled})
            self.assertEqual(enabled, nodes['SP_EnableAutoMarch']['enabled'])
            self.assertEqual(not enabled, nodes['SP_DisableAutoMarch']['enabled'])
            self.assertEqual(not enabled, nodes['EC_ActionSelect']['enabled'])
            self.assertEqual('aggressive', nodes['EC_ActionSelect']['custom_action_param']['strategy'])

    def test_damage_and_equipment_gates_recognize_before_branching(self):
        self.assertEqual('TemplateMatch', self.nodes['AC_CheckDamage']['recognition']['type'])
        self.assertEqual('TemplateMatch', self.nodes['AC_CheckEquipment']['recognition']['type'])
        self.assertIn('AC_CheckEquipment', self.nodes['U_PostSortieHub']['next'])

    def test_goal_and_repair_ownership_follow_selected_activity(self):
        for activity, prefix in ACTIVITIES.items():
            nodes = self.effective('Activity', {'选择活动': activity, prefix + '目标PT': 'Yes', 'TT_目标PT': 'Yes'})
            self.assertEqual(activity not in ['Underground', 'EdoCastle'], nodes['AC_CheckGoalPt']['enabled'])
            task = next(task for task in self.interface['task'] if task['entry'] == activity)
            self.assertEqual(task.get('label', task['name']), nodes['LogRepairCost']['action']['custom_action_param']['prefix'])

    def test_activity_routing_and_specific_options_are_isolated(self):
        option = self.interface['option']['选择活动']
        self.assertEqual(set(ACTIVITIES), {case['pipeline_override']['Activity']['next'][0] for case in option['cases'] if case['name'] != '当前活动'})
        for case in option['cases']:
            if case['name'] == '当前活动':
                continue
            entry = case['pipeline_override']['Activity']['next'][0]
            if entry == 'RegimentBattle':
                self.assertEqual('联队战 / 联队战 海边之阵', case['label'])
            else:
                self.assertNotIn('label', case)
            for key in case.get('option', []):
                self.assertTrue(key.startswith(ACTIVITIES[entry]), key)

    def test_current_activity_reuses_recognition_without_sortie_actions(self):
        option = self.interface['option']['选择活动']
        task = next(task for task in self.interface['task'] if task['entry'] == 'Activity')
        self.assertEqual(['自动选择活动', '选择活动'], task['option'][:2])
        toggle = self.interface['option']['自动选择活动']
        self.assertEqual('switch', toggle['type'])
        self.assertEqual('Yes', toggle['default_case'])
        self.assertEqual(['Yes', 'No'], [case['name'] for case in toggle['cases']])
        self.assertNotIn('当前活动', [case['name'] for case in option['cases']])
        self.assertEqual(len(ACTIVITIES), len(option['cases']))

        candidates = self.nodes['AD_DetectCurrentActivity']['next']
        for entry, prefix in ACTIVITIES.items():
            name = 'AD_Is' + entry + 'EventPage'
            self.assertIn(name, candidates)
            node = self.nodes[name]
            source = 'HK_IsEventPage1' if entry == 'Hyakki' else prefix + 'IsEventPage'
            self.assertEqual(self.nodes[source]['recognition'], node['recognition'])
            self.assertNotIn('action', node)
            self.assertFalse(node.get('next'))

        self.assertIn('[JumpBack]IsInMenu', candidates)
        self.assertIn('[JumpBack]IsInSortie', candidates)

    def test_equipment_supply_modes(self):
        """仅选中的补充方式可以影响公共刀装流程。"""
        route = ['EnterTroopRecord', 'EnterDirectAutoEquip', 'IsEquipmentShortagePopup']
        self.assertEqual(route, self.nodes['IsEquipmentShortagePopup']['next'])
        self.assertEqual(['VerifyEquipmentShortageTeamSelect'], self.nodes['EnterDirectAutoEquip']['next'])

        def check_route(nodes, direct):
            self.assertEqual(route, nodes['IsEquipmentShortagePopup']['next'])
            self.assertEqual(not direct, nodes['EnterTroopRecord'].get('enabled', True))
            self.assertEqual(direct, nodes['EnterDirectAutoEquip'].get('enabled', True))
            self.assertTrue(nodes['VerifyEquipmentShortageTeamSelect'].get('enabled', True))

        for entry, prefix in [('Sortie', 'S_'), ('Harvest', 'HV_'), ('Underground', 'U_'), ('Activity', 'A_')]:
            selections = {prefix + '补充刀装': True, prefix + '使用远程刀装': 'Yes'}
            if entry == 'Activity':
                selections['选择活动'] = 'Hanapai'
            with self.subTest(entry=entry):
                record = self.effective(entry, selections)
                check_route(record, False)
                self.assertTrue(record['StopOnRemainingShortage'].get('enabled', True))
                self.assertFalse(record['ConfirmRecordEquipmentShortage']['enabled'])
                self.assertFalse(record['EnsureRangedEquipmentEnabled']['enabled'])
                self.assertFalse(record['EnsureRangedEquipmentDisabled']['enabled'])

                selections[prefix + '记录不足时自动装备刀装'] = 'Yes'
                fallback = self.effective(entry, selections)
                check_route(fallback, False)
                self.assertTrue(fallback['ConfirmRecordEquipmentShortage']['enabled'])
                self.assertFalse(fallback['StopOnRemainingShortage']['enabled'])
                self.assertTrue(fallback['EnsureRangedEquipmentEnabled']['enabled'])

                selections[prefix + '刀装补充方式'] = '使用一键装备'
                for ranged in ['Yes', 'No']:
                    selections[prefix + '使用远程刀装'] = ranged
                    direct = self.effective(entry, selections)
                    self.assertTrue(direct['IsEquipmentShortagePopup'].get('enabled', True))
                    check_route(direct, True)
                    self.assertFalse(direct['ConfirmRecordEquipmentShortage']['enabled'])
                    self.assertFalse(direct['StopOnRemainingShortage']['enabled'])
                    self.assertEqual(ranged == 'Yes', direct['EnsureRangedEquipmentEnabled']['enabled'])
                    self.assertEqual(ranged == 'No', direct['EnsureRangedEquipmentDisabled']['enabled'])

                selections[prefix + '补充刀装'] = False
                disabled = self.effective(entry, selections)
                check_route(disabled, False)
                self.assertFalse(disabled['EnsureRangedEquipmentDisabled']['enabled'])

    def test_harvest_equipment_switch_preserves_other_branches(self):
        route = self.nodes['HV_PostSortieHub']['next']
        self.assertIn('THR_IsPreDamage', route)
        self.assertIn('HV_IsPostSwordDrop', route)
        self.assertLess(route.index('HV_StopOnEquipmentPopup'), route.index('IsEquipmentShortagePopup'))
        self.assertEqual(self.nodes['HV_StopOnEquipmentPopup']['recognition'],
                         self.nodes['IsEquipmentShortagePopup']['recognition'])
        for enabled in [False, True]:
            nodes = self.effective('Harvest', {'HV_补充刀装': enabled})
            self.assertEqual(route, nodes['HV_PostSortieHub']['next'])
            self.assertEqual(not enabled, nodes['HV_StopOnEquipmentPopup'].get('enabled', True))
            self.assertEqual(enabled, nodes['IsEquipmentShortagePopup'].get('enabled', False))

    def test_activity_equipment_switch_enables_internal_supply(self):
        option = self.interface['option']['A_补充刀装']
        override = option['cases'][0]['pipeline_override']
        self.assertTrue(override['IsEquipmentShortagePopup']['enabled'])
        self.assertTrue(override['AC_SupplyEquipment']['enabled'])
        self.assertFalse(override['AC_StopOnEquipmentPopup']['enabled'])
        self.assertFalse(self.nodes['IsEquipmentShortagePopup'].get('enabled', False))

    def test_task_anchors_and_goal_regions_are_not_shared(self):
        regions = set()
        for entry, prefix in ACTIVITIES.items():
            anchors = self.nodes[prefix + 'DetectWhereAmI']['anchor']
            self.assertEqual(prefix + 'DetectWhereAmI', anchors['Hub'])
            self.assertEqual(prefix + 'DetectWhereAmI', anchors['SupplyDone'])
            task = next(task for task in self.interface['task'] if task['entry'] == entry)
            goal = task.get('pipeline_override', {}).get('AC_CheckGoalPt')
            if goal and 'recognition' in goal:
                regions.add(tuple(goal['recognition']['param']['custom_recognition_param']['roi']))
        self.assertGreaterEqual(len(regions), 4)

    def test_references_exist(self):
        for name, node in self.nodes.items():
            following = node.get('next', [])
            errors = node.get('on_error', [])
            for ref in (following if isinstance(following, list) else [following]) + (errors if isinstance(errors, list) else [errors]):
                if ref.startswith('[Anchor]'):
                    continue
                self.assertIn(ref.removeprefix('[JumpBack]'), self.nodes, (name, ref))


if __name__ == '__main__':
    unittest.main()
